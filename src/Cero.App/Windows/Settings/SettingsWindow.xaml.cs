using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.App.Windows.Settings;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Win32;
using Cero.Platform;
using Windows.Graphics;
using WinRT.Interop;

namespace Cero.App.Windows;

/// <summary>Mica settings window shell hosting 9 tab UserControls, reload banner, and cross-page store sync.</summary>
public sealed partial class SettingsWindow : Window
{
    private const double BaseWidthDip = 780.0;
    private const double BaseHeightDip = 560.0;
    private const double MinWidthDip = 620.0;
    private const double MinHeightDip = 440.0;

    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(200);

    private readonly PreferencesStore _store;
    private readonly ResumeStore _resumeStore;
    private readonly Func<IReadOnlyList<PlayerStatus>> _getPlayerStatuses;
    private readonly Action<IReadOnlyList<int>?> _requestReloadPids;
    private readonly Dictionary<UIElement, int> _fadeVersions = [];
    private readonly ISettingsPage[] _pages;

    private DispatcherTimer? _statusRefreshTimer;
    private IReadOnlyList<PlayerStatus> _cachedPlayerStatuses = [];
    private readonly SettingsPageContext _ctx;
    private int _statusRefreshVersion;
    private bool _loading;
    private bool _isClosed;
    private bool _hasRefreshedOnce;
    private static long _lastFontChangeUtcTicks;
    private IntPtr _selfHwnd;
    private uint _lastMinSizeDpi;
    private bool _confirmingReload;
    private string _activePageTag = "General";
    private Preferences? _lastLocalSnapshot;

    public string ActivePageTag => _activePageTag;

    public SettingsWindow(
        PreferencesStore store,
        ResumeStore resumeStore,
        double ownerScale,
        IntPtr ownerHwnd,
        Func<IReadOnlyList<AudioDeviceItem>> getAudioDevices,
        Func<IReadOnlyList<PlayerStatus>> getPlayerStatuses,
        Action<IReadOnlyList<int>?> requestReloadPids,
        string? initialPage = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(resumeStore);
        ArgumentNullException.ThrowIfNull(getAudioDevices);
        ArgumentNullException.ThrowIfNull(getPlayerStatuses);
        ArgumentNullException.ThrowIfNull(requestReloadPids);
        _store = store;
        _resumeStore = resumeStore;
        _getPlayerStatuses = getPlayerStatuses;
        _requestReloadPids = requestReloadPids;

        InitializeComponent();

        // Owned by its player window so both share a single taskbar button and close together;
        // Minimize and Maximize are disabled to avoid the Win32 owned-window minimize stub.
        IntPtr selfHwnd = WindowNative.GetWindowHandle(this);
        _selfHwnd = selfHwnd;
        if (ownerHwnd != IntPtr.Zero)
            WindowNativeMethods.SetOwner(selfHwnd, ownerHwnd);

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Cero.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        SetTitleBar(SettingsDragArea);

        uint selfDpi = WindowNativeMethods.GetDpiForWindow(selfHwnd);
        double safeScale = selfDpi > 0
            ? selfDpi / 96.0
            : (double.IsFinite(ownerScale) && ownerScale > 0 ? ownerScale : 1.0);
        AppWindow.Resize(new SizeInt32(
            (int)Math.Round(BaseWidthDip * safeScale),
            (int)Math.Round(BaseHeightDip * safeScale)));

        _lastMinSizeDpi = selfDpi;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsResizable = true;
            presenter.PreferredMinimumWidth = (int)Math.Round(MinWidthDip * safeScale);
            presenter.PreferredMinimumHeight = (int)Math.Round(MinHeightDip * safeScale);
        }

        NavReloadLabel.Visibility = Visibility.Collapsed;
        NavReloadAccentLabel.Visibility = Visibility.Collapsed;

        var ctx = new SettingsPageContext
        {
            Store = _store,
            ResumeStore = _resumeStore,
            OwnerWindowId = AppWindow.Id,
            Dispatcher = DispatcherQueue,
            GetXamlRoot = () => Content.XamlRoot,
            IsClosed = () => _isClosed,
            HasRefreshedOnce = () => _hasRefreshedOnce,
            IsLoading = () => _loading,
            SetLoading = value => _loading = value,
            UpdatePref = UpdatePref,
            RefreshAll = Refresh,
            UpdateResetButtons = UpdateResetButtons,
            SetFadeVisible = SetFadeVisible,
            FocusNav = () => SettingsNav.Focus(FocusState.Programmatic),
            GetAudioDevices = getAudioDevices,
            NotifyFontsChanged = () =>
            {
                _lastFontChangeUtcTicks = DateTime.UtcNow.Ticks;
                UpdateRestartIndicators(_store.Current);
            },
            RebuildShortcuts = () => ShortcutsPage.BuildBoard(),
            RecordLocalSnapshot = next => _lastLocalSnapshot = next
        };

        _ctx = ctx;
        GeneralPage.Initialize(ctx);
        PlaybackPage.Initialize(ctx);
        VideoPage.Initialize(ctx);
        AudioPage.Initialize(ctx);
        SubtitlesPage.Initialize(ctx);
        UiPage.Initialize(ctx);
        InputPage.Initialize(ctx);
        ShortcutsPage.Initialize(ctx);
        AboutPage.Initialize(ctx);

        _pages =
        [
            GeneralPage,
            PlaybackPage,
            VideoPage,
            AudioPage,
            SubtitlesPage,
            UiPage,
            InputPage,
            ShortcutsPage,
            AboutPage
        ];

        Refresh();
        ShortcutsPage.BuildBoard();

        if (!string.IsNullOrWhiteSpace(initialPage))
            SelectPage(initialPage);

        AudioPage.RefreshAudioDevicesAsync(_store.Current.AudioDevice);
        RefreshRestartIndicatorsAsync(_store.Current);

        _store.Changed += OnStoreChanged;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += SettingsWindow_Closed;
    }

    public void SelectPage(string tag)
    {
        NavigationViewItem? item = SettingsNav.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
            SettingsNav.SelectedItem = item;
    }

    public void BringToForeground()
    {
        if (_isClosed)
            return;

        AudioPage.RefreshAudioDevicesAsync(_store.Current.AudioDevice);
        RefreshRestartIndicatorsAsync(_store.Current);

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd != IntPtr.Zero)
            _ = WindowNativeMethods.SetForegroundWindow(hwnd);

        Activate();
    }

    private void OnStoreChanged(Preferences snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed || ReferenceEquals(snapshot, _lastLocalSnapshot))
                return;

            Refresh(snapshot);
            if (!ShortcutsPage.IsDialogOpen)
                ShortcutsPage.BuildBoard();
        });
    }

    private void SettingsNav_PaneOpening(NavigationView sender, object args)
    {
        NavReloadLabel.Visibility = Visibility.Visible;
        NavReloadAccentLabel.Visibility = Visibility.Visible;
    }

    private void SettingsNav_PaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args)
    {
        NavReloadLabel.Visibility = Visibility.Collapsed;
        NavReloadAccentLabel.Visibility = Visibility.Collapsed;
    }

    private void SettingsCloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string? tag = (args.SelectedItem as NavigationViewItem)?.Tag as string;
        _activePageTag = string.IsNullOrWhiteSpace(tag) ? "General" : tag;

        GeneralPage.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        PlaybackPage.Visibility = tag == "Playback" ? Visibility.Visible : Visibility.Collapsed;
        VideoPage.Visibility = tag == "Video" ? Visibility.Visible : Visibility.Collapsed;
        AudioPage.Visibility = tag == "Audio" ? Visibility.Visible : Visibility.Collapsed;
        SubtitlesPage.Visibility = tag == "Subtitles" ? Visibility.Visible : Visibility.Collapsed;
        UiPage.Visibility = tag == "UI" ? Visibility.Visible : Visibility.Collapsed;
        InputPage.Visibility = tag == "Input" ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsPage.Visibility = tag == "Shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "Playback")
            PlaybackPage.UpdateClearResumeButton();
        else if (tag == "Audio")
            AudioPage.RefreshAudioDevicesAsync(_store.Current.AudioDevice);

        foreach (ISettingsPage page in _pages)
            page.UpdateSliderLabels();
    }

    private Preferences UpdatePref(Func<Preferences, Preferences> transform)
    {
        if (_loading)
            return _store.Current;

        Preferences prev = _store.Current;
        Preferences next = _store.Update(transform);
        _lastLocalSnapshot = next;
        UpdateResetButtons(next);
        UpdateRestartIndicators(next);
        if (next.VideoOutput != prev.VideoOutput || next.VideoProfile != prev.VideoProfile)
            RefreshRestartIndicatorsAsync(next);
        return next;
    }

    private void Refresh(Preferences? snapshot = null)
    {
        _loading = true;
        try
        {
            Preferences p = snapshot ?? _store.Current;
            foreach (ISettingsPage page in _pages)
                page.Refresh(p);

            foreach (ISettingsPage page in _pages)
                page.UpdateSliderLabels();

            foreach (ISettingsPage page in _pages)
                page.UpdateConditionalCards(p, _hasRefreshedOnce);

            UpdateResetButtons(p);
            UpdateRestartIndicators(p);
            _hasRefreshedOnce = true;
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateResetButtons(Preferences p)
    {
        foreach (ISettingsPage page in _pages)
            page.UpdateResetButtons(p);
    }

    private void UpdateRestartIndicators(Preferences p)
    {
        bool animate = _hasRefreshedOnce;
        IReadOnlyList<PlayerStatus> players = _cachedPlayerStatuses;
        bool outputDirty = players.Any(pl => pl.VideoOutput != p.VideoOutput);
        bool profileDirty = players.Any(pl => pl.VideoProfile != p.VideoProfile);
        bool fontDirty = _lastFontChangeUtcTicks > 0 && players.Any(pl => pl.StartedUtcTicks < _lastFontChangeUtcTicks);

        VideoPage.SetRestartBadges(outputDirty, profileDirty, animate);
        SubtitlesPage.SetRestartBadge(fontDirty, animate);

        var reasons = new List<string>(3);
        if (outputDirty) reasons.Add("Video renderer");
        if (profileDirty) reasons.Add("Quality profile");
        if (fontDirty) reasons.Add("Imported font");

        if (reasons.Count > 0)
        {
            int outdatedCount = GetOutdatedPids(players, p).Length;
            ToolTipService.SetToolTip(
                NavReloadAccentButton,
                outdatedCount > 1
                    ? $"Restart {outdatedCount} windows to apply: {string.Join(", ", reasons)}"
                    : $"Restart to apply: {string.Join(", ", reasons)}");
            NavReloadButton.Visibility = Visibility.Collapsed;
            NavReloadAccentButton.Visibility = Visibility.Visible;
        }
        else
        {
            NavReloadAccentButton.Visibility = Visibility.Collapsed;
            NavReloadButton.Visibility = Visibility.Visible;
        }
    }

    private void RefreshRestartIndicatorsAsync(Preferences p)
    {
        int version = Interlocked.Increment(ref _statusRefreshVersion);
        _ = Task.Run(() =>
        {
            IReadOnlyList<PlayerStatus> players = _getPlayerStatuses();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isClosed || version != Volatile.Read(ref _statusRefreshVersion))
                    return;

                _cachedPlayerStatuses = players;
                UpdateRestartIndicators(_store.Current);
            });
        });
    }

    private async void ReloadPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _confirmingReload || !_ctx.TryBeginDialog())
            return;

        _confirmingReload = true;
        try
        {
            bool onlyOutdated = ReferenceEquals(sender, NavReloadAccentButton);
            IReadOnlyList<PlayerStatus> players = await Task.Run(_getPlayerStatuses);
            if (_isClosed || players.Count == 0)
                return;

            _cachedPlayerStatuses = players;

            Preferences prefs = _store.Current;
            int[] targetPids = onlyOutdated
                ? GetOutdatedPids(players, prefs)
                : players.Select(pl => pl.Pid).ToArray();

            if (targetPids.Length == 0)
                return;

            if (players.Count <= 1)
            {
                TriggerReload(targetPids);
                return;
            }

            string message = onlyOutdated
                ? $"{targetPids.Length} of {players.Count} open Cero windows need a reload to apply your changes. Reload them at their current timestamps and pause states?"
                : $"{players.Count} Cero windows are currently open. Reload all windows at their current timestamps and pause states?";

            var dialog = new ContentDialog
            {
                Title = "Reload Cero",
                Content = message,
                PrimaryButtonText = onlyOutdated ? "Reload outdated" : "Reload all",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed || result != ContentDialogResult.Primary)
                return;

            TriggerReload(targetPids);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Reload confirmation dialog failed", ex);
        }
        finally
        {
            _confirmingReload = false;
            _ctx.EndDialog();
        }
    }

    private void TriggerReload(IReadOnlyList<int> targetPids)
    {
        _store.Flush();
        _resumeStore.Flush();
        _requestReloadPids(targetPids);
        if (!_isClosed)
            ScheduleStatusRefresh();
    }

    private void ScheduleStatusRefresh()
    {
        if (_statusRefreshTimer is not null)
            _statusRefreshTimer.Stop();

        _statusRefreshTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _statusRefreshTimer.Tick -= OnStatusRefreshTick;
        _statusRefreshTimer.Tick += OnStatusRefreshTick;
        _statusRefreshTimer.Start();
    }

    private void OnStatusRefreshTick(object? sender, object e)
    {
        if (_statusRefreshTimer is not null)
            _statusRefreshTimer.Stop();

        if (!_isClosed)
            RefreshRestartIndicatorsAsync(_store.Current);
    }

    private int[] GetOutdatedPids(IReadOnlyList<PlayerStatus> players, Preferences p)
    {
        return players
            .Where(pl =>
                pl.VideoOutput != p.VideoOutput ||
                pl.VideoProfile != p.VideoProfile ||
                (_lastFontChangeUtcTicks > 0 && pl.StartedUtcTicks < _lastFontChangeUtcTicks))
            .Select(pl => pl.Pid)
            .ToArray();
    }

    private void SetFadeVisible(UIElement element, bool visible, bool animate)
    {
        element.OpacityTransition ??= new ScalarTransition { Duration = FadeDuration };

        int version = _fadeVersions.TryGetValue(element, out int current) ? current + 1 : 1;
        _fadeVersions[element] = version;

        if (!animate)
        {
            element.Opacity = visible ? 1 : 0;
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (visible)
        {
            if (element.Visibility == Visibility.Visible && element.Opacity >= 0.99)
                return;

            if (element.Visibility != Visibility.Visible)
            {
                element.Opacity = 0;
                element.Visibility = Visibility.Visible;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isClosed && _fadeVersions.TryGetValue(element, out int latest) && latest == version)
                    element.Opacity = 1;
            });
            return;
        }

        if (element.Visibility != Visibility.Visible)
            return;

        element.Opacity = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FadeDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_isClosed && _fadeVersions.TryGetValue(element, out int latest) && latest == version)
                element.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_isClosed || (!args.DidPositionChange && !args.DidSizeChange) || _selfHwnd == IntPtr.Zero)
            return;

        uint dpi = WindowNativeMethods.GetDpiForWindow(_selfHwnd);
        if (dpi == 0 || dpi == _lastMinSizeDpi)
            return;

        _lastMinSizeDpi = dpi;
        if (sender.Presenter is OverlappedPresenter presenter)
        {
            double scale = dpi / 96.0;
            RectInt32 work = DisplayArea.GetFromWindowId(sender.Id, DisplayAreaFallback.Nearest).WorkArea;
            int maxW = Math.Max(1, (int)Math.Floor(work.Width * 0.85));
            int maxH = Math.Max(1, (int)Math.Floor(work.Height * 0.85));
            presenter.PreferredMinimumWidth = Math.Min(maxW, (int)Math.Round(MinWidthDip * scale));
            presenter.PreferredMinimumHeight = Math.Min(maxH, (int)Math.Round(MinHeightDip * scale));
        }
    }

    private void SettingsWindow_Closed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        if (_statusRefreshTimer is not null)
        {
            _statusRefreshTimer.Stop();
            _statusRefreshTimer.Tick -= OnStatusRefreshTick;
            _statusRefreshTimer = null;
        }

        AppWindow.Changed -= OnAppWindowChanged;
        _store.Changed -= OnStoreChanged;
        Closed -= SettingsWindow_Closed;
    }
}

