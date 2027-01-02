using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Persistence;
using Cero.Core.Preferences;
using Windows.Foundation;
using Windows.UI;

namespace Cero.App.Controllers;

/// <summary>Owns bottom OSD visibility, unified layout/scrim, empty-state Settings shell, marquee, chapter title, and dynamic subtitle lift.</summary>
public sealed class OsdController : IDisposable
{
    public const double ProximityHeightDip = 160.0;
    private const double MinEdgeScrimHeightDip = 180.0;
    private const double MaxEdgeScrimHeightDip = 280.0;
    private const double EdgeScrimHeightFraction = 0.30;
    private const double MinCompactScrimHeightDip = 84.0;
    private const double MaxCompactScrimHeightDip = 120.0;
    private const double CompactScrimHeightFraction = 0.42;
    private const byte CompactScrimMaxAlpha = 0xBF;
    private const double SubtitleClearanceMarginDip = 2.0;
    private const double EmptyChapterHeaderReserveDip = 14.0;

    private const double TitleSlideUpOffsetY = -14.0;
    private readonly Border _osdBar;
    private readonly Border _osdEdgeScrim;
    private readonly FrameworkElement _rootContainer;
    private readonly UIElement _titleRow;
    private readonly UIElement _timelineRow;
    private readonly UIElement _bottomControlsRow;
    private readonly UIElement _leftControlsGroup;
    private readonly UIElement _centerControlsGroup;
    private readonly UIElement _rightOptionalControlsGroup;
    private readonly Grid _titleContainer;
    private readonly TextBlock _titleText;
    private readonly TranslateTransform _titleTransform;
    private readonly TextBlock _chapterText;
    private readonly PlayerSession _session;
    private readonly IMediaEngine _engine;
    private readonly PreferencesStore _preferencesStore;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _chapterCollapseTimer;
    private readonly RectangleGeometry _titleClip = new();

    private int _chapterFadeVersion;
    private int _edgeGradientOpacityPercent = 80;
    private int _panelSurfaceOpacityPercent = 80;
    private int _floatingPillLengthPercent = 100;
    private Storyboard? _marqueeStoryboard;
    private bool _isVisible;
    private bool _isEmptyShell;
    private bool _isPointerNearBottom;
    private bool _isPointerInsideOsd;
    private bool _isFlyoutOpen;
    private bool _isContextMenuOpen;
    private bool _isScrubbing;
    private bool _keepOsdOnPause = true;
    private bool _showChapterInTitleBar = true;
    private OsdLayoutMode _layoutMode = OsdLayoutMode.EdgeGradient;
    private bool _isCompactOverlay;
    private readonly SolidColorBrush _transparentBrush = new(Colors.Transparent);
    private bool _disposed;

    public bool IsHeldOpen =>
        _isPointerNearBottom || _isPointerInsideOsd || _isFlyoutOpen || _isScrubbing;

    public bool IsContextMenuOpen => _isContextMenuOpen;
    public bool IsVisible => _isVisible;
    public event Action<bool>? VisibilityChanged;

    private bool ShouldHoldVisible =>
        IsHeldOpen || (_session.IsPaused && _keepOsdOnPause);

    public OsdController(
        Border osdBar,
        Border osdEdgeScrim,
        FrameworkElement rootContainer,
        UIElement titleRow,
        UIElement timelineRow,
        UIElement bottomControlsRow,
        UIElement leftControlsGroup,
        UIElement centerControlsGroup,
        UIElement rightOptionalControlsGroup,
        Grid titleContainer,
        TextBlock titleText,
        TranslateTransform titleTransform,
        TextBlock chapterText,
        PlayerSession session,
        IMediaEngine engine,
        PreferencesStore preferencesStore)
    {
        _osdBar = osdBar;
        _osdEdgeScrim = osdEdgeScrim;
        _rootContainer = rootContainer;
        _titleRow = titleRow;
        _timelineRow = timelineRow;
        _bottomControlsRow = bottomControlsRow;
        _leftControlsGroup = leftControlsGroup;
        _centerControlsGroup = centerControlsGroup;
        _rightOptionalControlsGroup = rightOptionalControlsGroup;
        _titleContainer = titleContainer;
        _titleText = titleText;
        _titleTransform = titleTransform;
        _chapterText = chapterText;
        _session = session;
        _engine = engine;
        _preferencesStore = preferencesStore;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hideTimer.Tick += OnHideTick;

        _chapterCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _chapterCollapseTimer.Tick += OnChapterCollapseTick;

        ApplyLayout(_layoutMode);
        ApplyEmptyShell();

        _osdBar.SizeChanged += OnOsdBarSizeChanged;
        _rootContainer.SizeChanged += OnRootContainerSizeChanged;
        _session.StateChanged += OnSessionStateChanged;
    }

    private void OnOsdBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isEmptyShell && _isVisible && e.NewSize.Height > 0)
            UpdateSubtitlePosition();
    }

    private void OnRootContainerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFloatingPillWidth();
        UpdateEdgeScrimHeight();
    }

    public void ApplyPreferences(double hideDelaySeconds, bool keepOsdOnPause)
    {
        double clamped = double.IsFinite(hideDelaySeconds) ? Math.Clamp(hideDelaySeconds, 1.0, 8.0) : 2.5;
        _hideTimer.Interval = TimeSpan.FromSeconds(clamped);
        _keepOsdOnPause = keepOsdOnPause;

        if (!_session.HasMedia)
            return;

        if (ShouldHoldVisible)
        {
            _hideTimer.Stop();
            SetVisible(true);
        }
        else if (_isVisible && !_isContextMenuOpen)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        UpdateSubtitlePosition();
    }

    public void SetCompactMode(bool isCompact)
    {
        if (_isCompactOverlay == isCompact)
            return;

        _isCompactOverlay = isCompact;
        if (_isEmptyShell)
            return;

        ApplyCompactChromeVisibility();
        ApplyLayout(_layoutMode);
    }

    private void ApplyCompactChromeVisibility()
    {
        _titleRow.Visibility = _isCompactOverlay ? Visibility.Collapsed : Visibility.Visible;
        _bottomControlsRow.Visibility = _isCompactOverlay ? Visibility.Collapsed : Visibility.Visible;
        _leftControlsGroup.Opacity = 1;
        _leftControlsGroup.IsHitTestVisible = true;
        _rightOptionalControlsGroup.Opacity = 1;
        _rightOptionalControlsGroup.IsHitTestVisible = true;
    }

    public void ApplyLayout(OsdLayoutMode layout)
    {
        _layoutMode = layout;

        if (_isCompactOverlay)
        {
            _osdBar.Margin = new Thickness(0);
            _osdBar.Padding = new Thickness(12, 4, 12, 10);
            _osdBar.CornerRadius = new CornerRadius(0);
        }
        else if (layout == OsdLayoutMode.FloatingPill)
        {
            _osdBar.Margin = new Thickness(8, 0, 8, 8);
            _osdBar.Padding = new Thickness(14, 8, 14, 8);
            _osdBar.CornerRadius = OsdSurfaceHelper.ResolveOverlayCornerRadius();
        }
        else if (layout == OsdLayoutMode.SolidPanel)
        {
            _osdBar.Margin = new Thickness(0);
            _osdBar.Padding = new Thickness(20, 12, 20, 12);
            _osdBar.CornerRadius = new CornerRadius(0);
        }
        else
        {
            _osdBar.Margin = new Thickness(0);
            _osdBar.Padding = new Thickness(20, 12, 20, 12);
            _osdBar.CornerRadius = new CornerRadius(0);
        }

        ApplyScrimTheme();
        UpdateFloatingPillWidth();
        UpdateEdgeScrimHeight();
        UpdateSubtitlePosition();
    }

    private void UpdateEdgeScrimHeight()
    {
        double rootHeight = _rootContainer.ActualHeight;
        double target;
        if (_isCompactOverlay)
        {
            target = rootHeight > 0
                ? Math.Clamp(rootHeight * CompactScrimHeightFraction, MinCompactScrimHeightDip, MaxCompactScrimHeightDip)
                : 96.0;
        }
        else
        {
            target = rootHeight > 0
                ? Math.Clamp(rootHeight * EdgeScrimHeightFraction, MinEdgeScrimHeightDip, MaxEdgeScrimHeightDip)
                : 240.0;
        }
        _osdEdgeScrim.Height = target;
    }

    public void ApplyFloatingPillLength(int percent)
    {
        _floatingPillLengthPercent = Math.Clamp(percent, 50, 100);
        UpdateFloatingPillWidth();
    }

    private void UpdateFloatingPillWidth()
    {
        if (!_isCompactOverlay && _layoutMode == OsdLayoutMode.FloatingPill && !_isEmptyShell)
        {
            _osdBar.HorizontalAlignment = HorizontalAlignment.Center;
            double available = Math.Max(0, _rootContainer.ActualWidth - 16.0);
            if (available > 0)
            {
                double minUsable = Math.Min(available, 440.0);
                double desired = available * (_floatingPillLengthPercent / 100.0);
                _osdBar.Width = Math.Clamp(desired, minUsable, available);
            }
            return;
        }

        _osdBar.HorizontalAlignment = HorizontalAlignment.Stretch;
        _osdBar.Width = double.NaN;
    }

    public void ApplyOpacityPreferences(int edgeGradientOpacityPercent, int panelSurfaceOpacityPercent)
    {
        _edgeGradientOpacityPercent = Math.Clamp(edgeGradientOpacityPercent, 40, 90);
        _panelSurfaceOpacityPercent = Math.Clamp(panelSurfaceOpacityPercent, 50, 92);
        ApplyScrimTheme();
    }

    public void ApplyScrimTheme()
    {
        if (_isEmptyShell)
        {
            _osdBar.Background = _transparentBrush;
            _osdBar.BorderThickness = new Thickness(0);
            _osdBar.BorderBrush = null;
            _osdEdgeScrim.Background = null;
            _osdEdgeScrim.Opacity = 0;
            return;
        }

        if (_isCompactOverlay)
        {
            _osdBar.Background = _transparentBrush;
            _osdBar.BorderThickness = new Thickness(0);
            _osdBar.BorderBrush = null;
            _osdEdgeScrim.Background = OsdSurfaceHelper.BuildLinearScrim(Colors.Black, CompactScrimMaxAlpha, darkAtStart: false);
            _osdEdgeScrim.Opacity = _isVisible ? 1 : 0;
            return;
        }

        if (_layoutMode == OsdLayoutMode.FloatingPill)
        {
            _osdBar.Background = OsdSurfaceHelper.BuildSurfaceBrush(_panelSurfaceOpacityPercent);
            _osdBar.BorderBrush = OsdSurfaceHelper.ResolveSurfaceBorderBrush();
            _osdBar.BorderThickness = new Thickness(1);
            _osdEdgeScrim.Background = null;
            _osdEdgeScrim.Opacity = 0;
            return;
        }

        if (_layoutMode == OsdLayoutMode.SolidPanel)
        {
            _osdBar.Background = OsdSurfaceHelper.BuildSurfaceBrush(_panelSurfaceOpacityPercent);
            _osdBar.BorderBrush = OsdSurfaceHelper.ResolveSurfaceBorderBrush();
            _osdBar.BorderThickness = new Thickness(0, 1, 0, 0);
            _osdEdgeScrim.Background = null;
            _osdEdgeScrim.Opacity = 0;
            return;
        }

        Color baseColor = OsdSurfaceHelper.ResolveScrimBaseColor();
        _osdBar.Background = _transparentBrush;
        _osdBar.BorderThickness = new Thickness(0);
        _osdBar.BorderBrush = null;
        _osdEdgeScrim.Background = OsdSurfaceHelper.BuildLinearScrim(baseColor, OsdSurfaceHelper.PercentToAlpha(_edgeGradientOpacityPercent), darkAtStart: false);
        _osdEdgeScrim.Opacity = _isVisible ? 1 : 0;
    }

    public void SetTitle(string title)
    {
        StopMarquee();
        _titleText.Text = string.IsNullOrWhiteSpace(title) ? "Cero" : title;
        UpdateTitleClip();
    }

    public void SetShowChapter(bool show)
    {
        _showChapterInTitleBar = show;
        SetChapterTitle(_session.CurrentChapterTitle);
    }

    public void SetChapterTitle(string? chapterTitle)
    {
        if (!_showChapterInTitleBar || string.IsNullOrWhiteSpace(chapterTitle))
        {
            if (_chapterText.Visibility != Visibility.Visible)
            {
                _chapterText.Text = string.Empty;
                _chapterText.Opacity = 0;
                _titleContainer.Translation = Vector3.Zero;
                return;
            }

            _chapterFadeVersion++;
            _chapterText.Opacity = 0;
            _titleContainer.Translation = Vector3.Zero;
            _chapterCollapseTimer.Stop();
            _chapterCollapseTimer.Start();
            return;
        }

        _chapterCollapseTimer.Stop();
        int version = ++_chapterFadeVersion;
        bool wasVisible = _chapterText.Visibility == Visibility.Visible && _chapterText.Opacity >= 0.99;
        _chapterText.Text = chapterTitle;
        _titleContainer.Translation = new Vector3(0f, (float)TitleSlideUpOffsetY, 0f);
        if (wasVisible)
            return;

        if (_chapterText.Visibility != Visibility.Visible)
        {
            _chapterText.Opacity = 0;
            _chapterText.Visibility = Visibility.Visible;
        }

        _chapterText.DispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed && _chapterFadeVersion == version)
                _chapterText.Opacity = 1;
        });
    }

    private void OnChapterCollapseTick(object? sender, object e)
    {
        _chapterCollapseTimer.Stop();
        if (_disposed)
            return;

        _chapterText.Text = string.Empty;
        _chapterText.Visibility = Visibility.Collapsed;
    }

    public void SetPointerNearBottom(bool nearBottom)
    {
        _isPointerNearBottom = nearBottom;
        Refresh();
    }

    public void SetPointerInsideOsd(bool inside)
    {
        _isPointerInsideOsd = inside;
        Refresh();
    }

    public void SetFlyoutOpen(bool open)
    {
        _isFlyoutOpen = open;
        Refresh();
    }

    public void SetContextMenuOpen(bool open)
    {
        _isContextMenuOpen = open;
        if (open)
        {
            // Keep an already-visible OSD open while navigating the menu, without forcing a hidden OSD to appear.
            if (_isVisible)
                _hideTimer.Stop();
            return;
        }

        Refresh();
    }

    public void SetScrubbing(bool scrubbing)
    {
        _isScrubbing = scrubbing;
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!_session.HasMedia)
        {
            ApplyEmptyShell();
            return;
        }

        ExitEmptyShell();

        if (ShouldHoldVisible)
        {
            _hideTimer.Stop();
            SetVisible(true);
            return;
        }

        if (_isVisible && !_isContextMenuOpen && !_hideTimer.IsEnabled)
            _hideTimer.Start();
    }

    public void Reveal()
    {
        if (_disposed || !_session.HasMedia)
            return;

        ExitEmptyShell();
        SetVisible(true);
        _hideTimer.Stop();
        if (!ShouldHoldVisible && !_isContextMenuOpen)
            _hideTimer.Start();
    }

    public void HideImmediate()
    {
        _hideTimer.Stop();
        StopMarquee();

        if (!_session.HasMedia)
        {
            ApplyEmptyShell();
            return;
        }

        SetVisible(false);
    }

    public void UpdateTitleClip()
    {
        double width = Math.Max(0, _titleContainer.ActualWidth);
        if (width <= 0)
            return;

        _titleClip.Rect = new Rect(0, 0, width, 32);
        if (!ReferenceEquals(_titleContainer.Clip, _titleClip))
            _titleContainer.Clip = _titleClip;
    }

    public void StartMarquee()
    {
        if (_isEmptyShell)
            return;

        StopMarquee();
        double containerWidth = _titleContainer.ActualWidth;
        if (containerWidth <= 0)
            return;

        _titleText.Measure(new Size(double.PositiveInfinity, 30));
        double overflow = _titleText.DesiredSize.Width - containerWidth;
        if (overflow <= 6)
            return;

        double durationSeconds = Math.Clamp(overflow / 45.0, 2.0, 12.0);
        var animation = new DoubleAnimation
        {
            From = 0,
            To = -overflow - 16,
            Duration = new Duration(TimeSpan.FromSeconds(durationSeconds)),
            BeginTime = TimeSpan.FromMilliseconds(250),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };

        Storyboard.SetTarget(animation, _titleTransform);
        Storyboard.SetTargetProperty(animation, "X");

        _marqueeStoryboard = new Storyboard();
        _marqueeStoryboard.Children.Add(animation);
        _marqueeStoryboard.Begin();
    }

    public void StopMarquee()
    {
        if (_marqueeStoryboard is not null)
        {
            _marqueeStoryboard.Stop();
            _marqueeStoryboard = null;
        }

        _titleTransform.X = 0;
    }

    public void UpdateSubtitlePosition()
    {
        if (!_engine.IsInitialized)
            return;

        double basePos = _preferencesStore.Current.SubPos;
        double targetPos = basePos;

        double rootHeight = _rootContainer.ActualHeight;
        if (!_isEmptyShell && _isVisible && rootHeight > 0)
        {
            double extraOffset = _layoutMode == OsdLayoutMode.FloatingPill ? 8.0 : 0.0;
            double emptyChapterOffset = _chapterText.Visibility == Visibility.Visible ? 0.0 : EmptyChapterHeaderReserveDip;
            double osdBottomClearance = Math.Max(0, _osdBar.ActualHeight - emptyChapterOffset) + extraOffset + SubtitleClearanceMarginDip;
            double liftedPos = (1.0 - (osdBottomClearance / rootHeight)) * 100.0;
            liftedPos = Math.Clamp(liftedPos, 50.0, 100.0);
            targetPos = Math.Min(basePos, liftedPos);
        }

        _engine.SetPropertyDouble("sub-pos", Math.Round(targetPos, 2));
    }

    /// <summary>Leaves ONLY the rightmost SettingsButton visible at the exact same OSD coordinates.</summary>
    private void ApplyEmptyShell()
    {
        _hideTimer.Stop();
        StopMarquee();
        _isEmptyShell = true;
        _isVisible = false;

        _titleRow.Visibility = Visibility.Collapsed;
        _timelineRow.Visibility = Visibility.Collapsed;
        _bottomControlsRow.Visibility = Visibility.Visible;

        _leftControlsGroup.Opacity = 0;
        _leftControlsGroup.IsHitTestVisible = false;
        _centerControlsGroup.Opacity = 0;
        _centerControlsGroup.IsHitTestVisible = false;
        _rightOptionalControlsGroup.Opacity = 0;
        _rightOptionalControlsGroup.IsHitTestVisible = false;

        ApplyScrimTheme();
        UpdateFloatingPillWidth();
        _osdBar.Opacity = 1;
        _osdBar.Translation = Vector3.Zero;
        _osdBar.IsHitTestVisible = true;
    }

    private void ExitEmptyShell()
    {
        if (!_isEmptyShell)
            return;

        _isEmptyShell = false;
        _timelineRow.Visibility = Visibility.Visible;
        ApplyCompactChromeVisibility();
        _centerControlsGroup.Opacity = 1;
        _centerControlsGroup.IsHitTestVisible = true;

        ApplyScrimTheme();
        UpdateFloatingPillWidth();
        _osdBar.Opacity = 0;
        _osdBar.Translation = new Vector3(0, 12, 0);
        _osdBar.IsHitTestVisible = false;
    }

    private void SetVisible(bool visible)
    {
        if (visible == _isVisible)
            return;

        _isVisible = visible;
        _osdBar.Opacity = visible ? 1 : 0;
        _osdBar.Translation = visible ? Vector3.Zero : new Vector3(0, 12, 0);
        _osdBar.IsHitTestVisible = visible;
        _osdEdgeScrim.Opacity = visible && !_isEmptyShell && (_isCompactOverlay || _layoutMode == OsdLayoutMode.EdgeGradient) ? 1 : 0;
        VisibilityChanged?.Invoke(visible);
        UpdateSubtitlePosition();
    }

    private void OnSessionStateChanged()
    {
        SetChapterTitle(_session.CurrentChapterTitle);
        Refresh();
    }

    private void OnHideTick(object? sender, object e)
    {
        _hideTimer.Stop();
        if (!_session.HasMedia || ShouldHoldVisible || _isContextMenuOpen)
            return;

        SetVisible(false);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTick;
        _chapterCollapseTimer.Stop();
        _chapterCollapseTimer.Tick -= OnChapterCollapseTick;
        _osdBar.SizeChanged -= OnOsdBarSizeChanged;
        _rootContainer.SizeChanged -= OnRootContainerSizeChanged;
        _session.StateChanged -= OnSessionStateChanged;
        StopMarquee();
    }
}
