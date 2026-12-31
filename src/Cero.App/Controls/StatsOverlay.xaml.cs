using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Windows.Foundation;

namespace Cero.App.Controls;

/// <summary>Adaptive card-based live media info HUD with scrolling headers, color-coded hwdec status, and cached paused bitrates.</summary>
public sealed partial class StatsOverlay : UserControl, IDisposable
{
    private const double DefaultTopInsetDip = 56.0;
    private const double SideInsetDip = 16.0;
    private const double BottomGapDip = 12.0;
    private const double TwoColumnMinWidthDip = 520.0;
    private const double TwoColumnTargetWidthDip = 540.0;
    private const double SingleColumnWidthDip = 310.0;
    private const double SingleColumnMinHeightNoSubDip = 360.0;
    private const double SingleColumnMinHeightWithSubDip = 410.0;

    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _hideTimer;
    private readonly MarqueeState _fileNameMarquee;
    private readonly MarqueeState _fileTitleMarquee;

    private FrameworkElement? _boundsRoot;
    private FrameworkElement? _osdBar;
    private Func<MediaStats>? _statsProvider;
    private Func<bool>? _isPausedProvider;
    private Func<HwDecodeMode>? _hwDecodePrefProvider;
    private StatsDisplayMode _displayMode = StatsDisplayMode.Toggle;
    private double _topInsetDip = DefaultTopInsetDip;
    private bool _isTwoColumn;
    private bool _hasSubtitle;
    private bool _livePulseOn = true;
    private bool _isVisible;
    private bool _disposed;
    private string _lastBadgesSignature = string.Empty;

    public bool IsOpen => _isVisible;
    public event Action<bool>? VisibilityChanged;

    public StatsOverlay()
    {
        InitializeComponent();
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += OnRefreshTick;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.0) };
        _hideTimer.Tick += OnHideTick;

        _fileNameMarquee = new MarqueeState(StatFileNameContainer, StatFileName, StatFileNameTransform, 20.0);
        _fileTitleMarquee = new MarqueeState(StatFileTitleContainer, StatFileTitleRow, StatFileTitleTransform, 16.0);
        StatsScroll.ViewChanged += OnStatsScrollChanged;
        StatsScroll.SizeChanged += OnStatsScrollSizeChanged;
        StatsContentPanel.SizeChanged += OnStatsScrollSizeChanged;
        SetIconStyle(IconStyleMode.Outlined);
    }

    public void SetIconStyle(IconStyleMode style)
    {
        AppIcons.Apply(StatVideoIconHost, AppIconId.Video, style);
        AppIcons.Apply(StatSubIconHost, AppIconId.Subtitles, style);
        AppIcons.Apply(StatAudioIconHost, AppIconId.Audio, style);
    }

    public void Configure(
        Func<MediaStats> statsProvider,
        Func<bool> isPausedProvider,
        Func<HwDecodeMode> hwDecodePrefProvider)
    {
        _statsProvider = statsProvider;
        _isPausedProvider = isPausedProvider;
        _hwDecodePrefProvider = hwDecodePrefProvider;
    }

    /// <summary>Tracks host window and OSD bar sizes so the overlay switches columns and never overlaps the OSD.</summary>
    public void AttachBounds(FrameworkElement rootContainer, FrameworkElement? osdBar)
    {
        DetachBounds();
        _boundsRoot = rootContainer;
        _osdBar = osdBar;
        _boundsRoot.SizeChanged += OnHostBoundsChanged;
        if (_osdBar is not null)
            _osdBar.SizeChanged += OnHostBoundsChanged;
        UpdateLayoutBounds();
    }

    public void SetTopInset(double topInsetDip)
    {
        _topInsetDip = Math.Max(SideInsetDip, topInsetDip);
        StatsCard.Margin = new Thickness(SideInsetDip, _topInsetDip, SideInsetDip, SideInsetDip);
        UpdateLayoutBounds();
    }

    public void ApplyDisplayPreferences(StatsDisplayMode mode, double hideDelaySeconds)
    {
        _displayMode = mode;
        double clamped = double.IsFinite(hideDelaySeconds) ? Math.Clamp(hideDelaySeconds, 3.0, 30.0) : 5.0;
        _hideTimer.Interval = TimeSpan.FromSeconds(clamped);

        _hideTimer.Stop();
        if (_isVisible && _displayMode == StatsDisplayMode.AutoHide)
            _hideTimer.Start();
    }

    public void Toggle()
    {
        if (_isVisible)
            Hide();
        else
            Show();
    }

    public bool HideIfOpen()
    {
        if (!_isVisible)
            return false;

        Hide();
        return true;
    }

    public void Show()
    {
        if (_disposed)
            return;

        _isVisible = true;
        UpdateLayoutBounds();
        StatsCard.Opacity = 1;
        Refresh();
        UpdateCardHitTest();
        _refreshTimer.Start();
        _hideTimer.Stop();

        if (_displayMode == StatsDisplayMode.AutoHide)
            _hideTimer.Start();

        VisibilityChanged?.Invoke(true);
    }

    public void Hide()
    {
        bool wasVisible = _isVisible;
        _isVisible = false;
        StatsCard.IsHitTestVisible = false;
        StatsCard.Opacity = 0;
        _refreshTimer.Stop();
        _hideTimer.Stop();
        StopMarquee(_fileNameMarquee);
        StopMarquee(_fileTitleMarquee);
        SetBitrateLoading(StatVideoBitrateBar, isLoading: false);
        SetBitrateLoading(StatAudioBitrateBar, isLoading: false);
        if (wasVisible)
            VisibilityChanged?.Invoke(false);
    }

    public void Refresh()
    {
        if (!_isVisible || _statsProvider is null)
            return;

        MediaStats stats = _statsProvider();
        bool isPaused = _isPausedProvider?.Invoke() ?? false;
        HwDecodeMode requestedHw = _hwDecodePrefProvider?.Invoke() ?? HwDecodeMode.AutoSafe;

        string fileName = string.IsNullOrWhiteSpace(stats.FileName) ? "—" : stats.FileName;
        StatFileName.Text = fileName;
        UpdateMarquee(_fileNameMarquee, forceRestart: false);

        bool hasDistinctTitle = !string.IsNullOrWhiteSpace(stats.MediaTitle) &&
                                !string.Equals(stats.MediaTitle, fileName, StringComparison.OrdinalIgnoreCase);
        StatFileTitleContainer.Visibility = hasDistinctTitle ? Visibility.Visible : Visibility.Collapsed;
        if (hasDistinctTitle)
        {
            StatFileTitleRow.Text = stats.MediaTitle!;
            UpdateMarquee(_fileTitleMarquee, forceRestart: false);
        }
        else
        {
            StatFileTitleRow.Text = string.Empty;
            StopMarquee(_fileTitleMarquee);
        }

        PopulateBadges(stats);

        string vCodec = (stats.VideoFormat ?? stats.VideoCodec ?? "—").ToUpperInvariant();
        StatVideoCodec.Text = !string.IsNullOrWhiteSpace(stats.VideoProfile)
            ? $"{vCodec} [{stats.VideoProfile}]"
            : vCodec;

        UpdateHwDecPill(stats.HwDecCurrent, requestedHw);

        double fps = stats.ContainerFps is double cfps && cfps > 0
            ? cfps
            : (stats.EstimatedVfFps ?? 0);
        StatFps.Text = fps > 0 ? $"{fps:F3} fps" : "—";

        if (stats.WidthPx is long w && w > 0 && stats.HeightPx is long h && h > 0)
            StatResolution.Text = $"{w}×{h}";
        else
            StatResolution.Text = "—";

        string colorMatrix = string.IsNullOrWhiteSpace(stats.ColorMatrix) ? "—" : stats.ColorMatrix;
        string transfer = string.IsNullOrWhiteSpace(stats.Transfer) ? "—" : stats.Transfer;
        StatColorInfo.Text = $"{colorMatrix} / {transfer}";

        UpdateBitrate(StatVideoBitrate, StatVideoBitrateBar, stats.VideoBitrateBps, isPaused);
        UpdateLiveDot(StatVideoLiveDot, stats.VideoBitrateBps, isPaused, _livePulseOn);

        string aCodec = string.IsNullOrWhiteSpace(stats.AudioCodecName)
            ? "—"
            : stats.AudioCodecName.ToUpperInvariant();
        long chIn = stats.AudioChannels ?? 0;
        long chOut = stats.AudioOutputChannels ?? 0;
        StatAudioCodec.Text = chIn > 0 && chOut > 0 && chIn != chOut
            ? $"{aCodec} · {chIn}ch \u2192 {chOut}ch"
            : (chIn > 0 ? $"{aCodec} · {chIn} ch" : aCodec);

        long srIn = stats.AudioSampleRateHz ?? 0;
        long srOut = stats.AudioOutputSampleRateHz ?? 0;
        StatAudioSampleRate.Text = srIn > 0 && srOut > 0 && srIn != srOut
            ? $"{srIn} \u2192 {srOut} Hz"
            : (srIn > 0 ? $"{srIn} Hz" : "—");

        StatAudioLang.Text = string.IsNullOrWhiteSpace(stats.AudioLang)
            ? "und"
            : stats.AudioLang.ToUpperInvariant();

        UpdateBitrate(StatAudioBitrate, StatAudioBitrateBar, stats.AudioBitrateBps, isPaused);
        UpdateLiveDot(StatAudioLiveDot, stats.AudioBitrateBps, isPaused, _livePulseOn);
        _livePulseOn = !_livePulseOn;

        bool hasSub = !string.IsNullOrWhiteSpace(stats.SubtitleCodec);
        if (hasSub)
        {
            StatSubSection.Visibility = Visibility.Visible;
            string subCodec = stats.SubtitleCodec!.ToUpperInvariant();
            string subLang = string.IsNullOrWhiteSpace(stats.SubtitleLang) ? "und" : stats.SubtitleLang.ToUpperInvariant();
            StatSubInfo.Text = $"{subCodec} · {subLang}";
        }
        else
        {
            StatSubSection.Visibility = Visibility.Collapsed;
        }

        if (hasSub != _hasSubtitle)
        {
            _hasSubtitle = hasSub;
            UpdateLayoutBounds();
        }
    }

    private void UpdateLayoutBounds()
    {
        if (_boundsRoot is null)
            return;

        double rootW = _boundsRoot.ActualWidth;
        double rootH = _boundsRoot.ActualHeight;
        if (rootW <= 0 || rootH <= 0)
            return;

        double availableW = Math.Max(220.0, rootW - (SideInsetDip * 2.0));
        double osdReserve = _osdBar is not null && _osdBar.ActualHeight > 0
            ? _osdBar.ActualHeight + _osdBar.Margin.Bottom + BottomGapDip
            : SideInsetDip;
        double availableH = Math.Max(120.0, rootH - _topInsetDip - osdReserve);

        double singleColNeededH = _hasSubtitle ? SingleColumnMinHeightWithSubDip : SingleColumnMinHeightNoSubDip;
        bool useTwoColumns = availableH < singleColNeededH && availableW >= TwoColumnMinWidthDip;

        if (useTwoColumns != _isTwoColumn)
        {
            _isTwoColumn = useTwoColumns;
            if (useTwoColumns)
            {
                StatsCardsGrid.ColumnSpacing = 8;
                Grid.SetRow(StatsPrimaryColumn, 0);
                Grid.SetColumn(StatsPrimaryColumn, 0);
                Grid.SetColumnSpan(StatsPrimaryColumn, 1);

                Grid.SetRow(StatsSecondaryColumn, 0);
                Grid.SetColumn(StatsSecondaryColumn, 1);
                Grid.SetColumnSpan(StatsSecondaryColumn, 1);
            }
            else
            {
                StatsCardsGrid.ColumnSpacing = 0;
                Grid.SetRow(StatsPrimaryColumn, 0);
                Grid.SetColumn(StatsPrimaryColumn, 0);
                Grid.SetColumnSpan(StatsPrimaryColumn, 2);

                Grid.SetRow(StatsSecondaryColumn, 1);
                Grid.SetColumn(StatsSecondaryColumn, 0);
                Grid.SetColumnSpan(StatsSecondaryColumn, 2);
            }
        }

        StatsCard.Width = useTwoColumns
            ? Math.Min(TwoColumnTargetWidthDip, availableW)
            : Math.Min(SingleColumnWidthDip, availableW);

        StatsCard.MaxHeight = availableH;
        UpdateCardHitTest();
    }

    private void UpdateCardHitTest() =>
        StatsCard.IsHitTestVisible = _isVisible && StatsScroll.ScrollableHeight > 0.5;

    private void OnStatsScrollChanged(object? sender, ScrollViewerViewChangedEventArgs e) =>
        UpdateCardHitTest();

    private void OnStatsScrollSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateCardHitTest();

    private void PopulateBadges(MediaStats stats)
    {
        var pills = new List<string>(3);

        if (stats.WidthPx is long w && stats.HeightPx is long h && w > 0 && h > 0)
        {
            if (w >= 3800 || h >= 2100) pills.Add("4K");
            else if (w >= 2500 || h >= 1400) pills.Add("1440P");
            else if (w >= 1900 || h >= 1060) pills.Add("1080P");
            else if (w >= 1260 || h >= 700) pills.Add("720P");
        }

        if (!string.IsNullOrWhiteSpace(stats.FileFormat))
            pills.Add(stats.FileFormat.Split(',')[0].Trim().ToUpperInvariant());

        if (stats.FileSizeBytes is long bytes && bytes > 0)
            pills.Add(MediaStats.FormatBytes(bytes));

        string signature = pills.Count == 0 ? string.Empty : string.Join('|', pills);
        if (string.Equals(signature, _lastBadgesSignature, StringComparison.Ordinal))
            return;

        _lastBadgesSignature = signature;
        StatBadgesPanel.Children.Clear();

        if (pills.Count == 0)
        {
            StatBadgesPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var resources = Application.Current.Resources;
        CornerRadius radius = resources["ControlCornerRadius"] is CornerRadius cr ? cr : new CornerRadius(4);
        foreach (string label in pills)
        {
            var badgeText = new TextBlock
            {
                Text = label,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = resources["PlayerStatsValueBrush"] as Brush
            };
            Typography.SetNumeralAlignment(badgeText, FontNumeralAlignment.Tabular);

            StatBadgesPanel.Children.Add(new Border
            {
                Background = resources["PlayerSectionCardBrush"] as Brush,
                BorderBrush = resources["PlayerSurfaceBorderBrush"] as Brush,
                BorderThickness = new Thickness(1),
                CornerRadius = radius,
                Padding = new Thickness(6, 1, 6, 1),
                Child = badgeText
            });
        }

        StatBadgesPanel.Visibility = Visibility.Visible;
    }

    private void UpdateHwDecPill(string? hwDecCurrent, HwDecodeMode requestedMode)
    {
        bool isActive = !string.IsNullOrWhiteSpace(hwDecCurrent) &&
                        !string.Equals(hwDecCurrent, "no", StringComparison.OrdinalIgnoreCase);

        var resources = Application.Current.Resources;
        if (isActive)
        {
            StatHwDec.Text = hwDecCurrent!;
            StatHwDecPill.Background = resources["PlayerHwActiveBgBrush"] as Brush;
            StatHwDec.Foreground = resources["PlayerHwActiveFgBrush"] as Brush;
        }
        else if (requestedMode != HwDecodeMode.Off)
        {
            StatHwDec.Text = "software";
            StatHwDecPill.Background = resources["PlayerHwFallbackBgBrush"] as Brush;
            StatHwDec.Foreground = resources["PlayerHwFallbackFgBrush"] as Brush;
        }
        else
        {
            StatHwDec.Text = "off";
            StatHwDecPill.Background = resources["PlayerHwOffBgBrush"] as Brush;
            StatHwDec.Foreground = resources["PlayerHwOffFgBrush"] as Brush;
        }
    }

    private void UpdateMarquee(MarqueeState state, bool forceRestart)
    {
        double containerWidth = Math.Max(0, state.Container.ActualWidth);
        if (containerWidth <= 0)
            return;

        state.Clip.Rect = new Rect(0, 0, containerWidth, state.Height);
        if (!ReferenceEquals(state.Container.Clip, state.Clip))
            state.Container.Clip = state.Clip;

        string currentText = state.Text.Text ?? string.Empty;
        if (!forceRestart &&
            string.Equals(state.LastText, currentText, StringComparison.Ordinal) &&
            Math.Abs(state.LastWidth - containerWidth) < 0.5)
        {
            return;
        }

        if (!_isVisible || string.IsNullOrEmpty(currentText))
        {
            StopMarquee(state);
            return;
        }

        state.Text.Measure(new Size(double.PositiveInfinity, state.Height));
        double overflow = state.Text.DesiredSize.Width - containerWidth;
        if (overflow <= 4.0)
        {
            StopMarquee(state);
            state.LastText = currentText;
            state.LastWidth = containerWidth;
            return;
        }

        StopMarquee(state);
        state.LastText = currentText;
        state.LastWidth = containerWidth;

        double durationSeconds = Math.Clamp(overflow / 36.0, 2.0, 14.0);
        var animation = new DoubleAnimation
        {
            From = 0,
            To = -overflow - 8.0,
            Duration = new Duration(TimeSpan.FromSeconds(durationSeconds)),
            BeginTime = TimeSpan.FromMilliseconds(800),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };

        Storyboard.SetTarget(animation, state.Transform);
        Storyboard.SetTargetProperty(animation, "X");

        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        state.Storyboard = storyboard;
        storyboard.Begin();
    }

    private static void StopMarquee(MarqueeState state)
    {
        if (state.Storyboard is not null)
        {
            state.Storyboard.Stop();
            state.Storyboard = null;
        }

        state.Transform.X = 0;
        state.LastText = null;
        state.LastWidth = 0;
    }

    private void StatMarqueeContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ReferenceEquals(sender, StatFileNameContainer))
            UpdateMarquee(_fileNameMarquee, forceRestart: false);
        else if (ReferenceEquals(sender, StatFileTitleContainer))
            UpdateMarquee(_fileTitleMarquee, forceRestart: false);
    }

    private void OnHostBoundsChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutBounds();

    private static void UpdateBitrate(TextBlock target, ProgressBar bar, double? bitrateBps, bool isPaused)
    {
        if (bitrateBps is double bps && double.IsFinite(bps) && bps > 0)
        {
            target.Text = MediaStats.FormatBitrate(bps);
            SetBitrateLoading(bar, isLoading: false);
            return;
        }

        if (isPaused)
        {
            target.Text = "Playback paused";
            SetBitrateLoading(bar, isLoading: false);
            return;
        }

        target.Text = string.Empty;
        SetBitrateLoading(bar, isLoading: true);
    }

    private void UpdateLiveDot(Microsoft.UI.Xaml.Shapes.Ellipse dot, double? bitrateBps, bool isPaused, bool pulseOn)
    {
        var resources = Application.Current.Resources;
        bool hasLive = !isPaused && bitrateBps is double bps && double.IsFinite(bps) && bps > 0;
        if (hasLive)
        {
            dot.Fill = resources["PlayerHwActiveFgBrush"] as Brush;
            dot.Opacity = pulseOn ? 1.0 : 0.35;
        }
        else
        {
            dot.Fill = resources["PlayerStatsLabelBrush"] as Brush;
            dot.Opacity = 0.35;
        }
    }

    private static void SetBitrateLoading(ProgressBar bar, bool isLoading)
    {
        bar.IsIndeterminate = isLoading;
        bar.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefreshTick(object? sender, object e) => Refresh();

    private void OnHideTick(object? sender, object e) => Hide();

    private void DetachBounds()
    {
        if (_boundsRoot is not null)
        {
            _boundsRoot.SizeChanged -= OnHostBoundsChanged;
            _boundsRoot = null;
        }

        if (_osdBar is not null)
        {
            _osdBar.SizeChanged -= OnHostBoundsChanged;
            _osdBar = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _refreshTimer.Stop();
        _hideTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTick;
        _hideTimer.Tick -= OnHideTick;
        StatsScroll.ViewChanged -= OnStatsScrollChanged;
        StatsScroll.SizeChanged -= OnStatsScrollSizeChanged;
        StatsContentPanel.SizeChanged -= OnStatsScrollSizeChanged;
        DetachBounds();
        StopMarquee(_fileNameMarquee);
        StopMarquee(_fileTitleMarquee);
        SetBitrateLoading(StatVideoBitrateBar, isLoading: false);
        SetBitrateLoading(StatAudioBitrateBar, isLoading: false);
    }

    private sealed class MarqueeState(Grid container, TextBlock text, TranslateTransform transform, double height)
    {
        public Grid Container { get; } = container;
        public TextBlock Text { get; } = text;
        public TranslateTransform Transform { get; } = transform;
        public double Height { get; } = height;
        public RectangleGeometry Clip { get; } = new();
        public Storyboard? Storyboard { get; set; }
        public string? LastText { get; set; }
        public double LastWidth { get; set; }
    }
}
