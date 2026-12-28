using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Cero.App.Composition;
using Cero.App.Controllers;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Win32;
using Cero.Platform;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;

namespace Cero.App.Windows;

/// <summary>Thin WinUI composition root delegating all playback, chrome, and input logic to PlayerComposer.</summary>
public sealed partial class MainWindow : Window
{
    private const int LaunchTimeoutMs = 1000;
    private const int SurfaceReadyDelayMs = 150;

    private readonly PlayerComposer _composer;
    private readonly VideoOutputMode _launchVideoOutput;
    private readonly VideoProfileMode _launchVideoProfile;
    private readonly long _launchStartedUtcTicks = DateTime.UtcNow.Ticks;
    private readonly double? _initialReloadPositionSeconds;
    private readonly bool _initialReloadPaused;
    private readonly string? _initialSettingsPage;
    private readonly bool _showReloadedToast;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _launchTimeoutTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _surfaceReadyTimer;
    private SettingsWindow? _settingsWindow;
    private Exception? _pendingStartupError;
    private string? _pendingFilePath;
    private IntPtr _currentSwapChainPtr;
    private IntPtr _pendingSwapChainPtr;
    private int _emptyStateVersion;
    private int _lastPhysicalWidthPx;
    private int _lastPhysicalHeightPx;
    private Point _lastPointerPos = new(-1, -1);
    private IconStyleMode _currentIconStyle = IconStyleMode.Outlined;
    private bool _isMaximized;
    private bool _isPreActivating;
    private bool _hasLaunchVideoSize;
    private bool _hasPreInitializedEngine;
    private bool _hasActivated;
    private bool _isPanelLoaded;
    private bool _isReloading;
    private bool _isClosing;
    private bool _isShortcutsOverlayOpen;
    private bool _isWindowActive = true;

    public MainWindow(string? initialFilePath)
    {
        _pendingFilePath = initialFilePath;
        LaunchOptions options = Program.LaunchOptions;
        _initialReloadPositionSeconds = options.ReloadPositionSeconds;
        _initialReloadPaused = options.ReloadPaused;
        _initialSettingsPage = options.OpenSettingsPage;
        _showReloadedToast = options.IsReloaded;
        _launchVideoOutput = Program.PreferencesStore.Current.VideoOutput;
        _launchVideoProfile = Program.PreferencesStore.Current.VideoProfile;
        InitializeComponent();

        Title = "Cero";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TopBarDragArea);

        _composer = new PlayerComposer(
            window: this,
            dispatcher: DispatcherQueue,
            preferencesStore: Program.PreferencesStore,
            resumeStore: Program.ResumeStore,
            toastPill: ToastPill,
            toastIconHost: ToastIconHost,
            toastTextBlock: ToastTextBlock,
            rootContainer: RootGrid,
            videoCursorHost: VideoCursorHost,
            topBarRegion: TopBarRegion,
            topBarSurface: TopBarSurface,
            topBarDragArea: TopBarDragArea,
            topBarCaptionPill: TopBarCaptionPill,
            minimizeButton: MinimizeButton,
            maximizeRestoreButton: MaximizeRestoreButton,
            closeButton: CloseButton,
            osdBar: OsdBar,
            osdTitleRow: OsdTitleRow,
            osdTimelineRow: OsdTimelineRow,
            osdLeftGroup: OsdLeftControlsGroup,
            osdCenterGroup: OsdCenterControlsGroup,
            osdRightOptionalGroup: OsdRightOptionalControlsGroup,
            osdTitleContainer: OsdTitleContainer,
            osdTitleText: OsdTitleText,
            osdTitleTransform: OsdTitleTransform,
            osdChapterText: OsdChapterText,
            timelineSlider: TimelineSlider,
            elapsedText: ElapsedText,
            durationText: DurationText,
            seekPreviewCard: SeekPreviewCard,
            seekPreviewTransform: SeekPreviewTransform,
            seekPreviewChapterText: SeekPreviewChapterText,
            seekPreviewTimeText: SeekPreviewTimeText,
            audioTrackButton: AudioTrackButton,
            subtitleTrackButton: SubtitleTrackButton,
            chapterButton: ChapterButton,
            previousTrackButton: PreviousTrackButton,
            nextTrackButton: NextTrackButton,
            playPauseIconHost: PlayPauseIconHost,
            volumeSlider: VolumeSlider,
            volumeIconHost: VolumeIconHost,
            statsOverlay: StatsOverlay,
            onFileOpened: OnFileOpened,
            onResetToEmptyState: OnResetToEmptyState,
            applyOsdButtonVisibility: ApplyOsdButtonVisibility,
            applyIconStyle: ApplyIconStyle,
            togglePlaylist: TogglePlaylistFlyout,
            onShadersChanged: UpdateOsdActiveIndicators,
            toggleAlwaysOnTop: ToggleAlwaysOnTop,
            toggleShortcutsOverlay: ToggleShortcutsOverlay,
            closeShortcutsOverlayIfOpen: CloseShortcutsOverlayIfOpen,
            isShortcutsOverlayOpen: () => _isShortcutsOverlayOpen,
            openSettings: () => OpenSettings(),
            restoreFocus: RestoreKeyboardFocus);

        _composer.Engine.SwapChainChanged += OnSwapChainChanged;
        _composer.Engine.VideoSizeChanged += OnVideoSizeChanged;
        _composer.Chrome.FullscreenChanged += OnFullscreenChanged;
        _composer.Chrome.MaximizedChanged += OnMaximizedChanged;
        _composer.Session.StateChanged += UpdateOsdActiveIndicators;
        StatsOverlay.VisibilityChanged += OnStatsVisibilityChanged;
        RootGrid.ActualThemeChanged += OnActualThemeChanged;
        Activated += MainWindow_Activated;

        _composer.Settings.ApplyCurrent(allowAutofit: false);
        if (options.ReloadPinned)
            _composer.Chrome.SetAlwaysOnTop(true);
        SyncAlwaysOnTopUi(_composer.Chrome.IsAlwaysOnTop);
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Cero.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        AppWindow.Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
    }

    /// <summary>Starts playback pre-probe when launched with a file and FitWindowToVideo enabled, activating once sized.</summary>
    public void StartLaunch()
    {
        if (_isClosing || _hasActivated)
            return;

        LaunchOptions options = Program.LaunchOptions;
        Preferences launchPrefs = Program.PreferencesStore.Current;
        bool hasReloadBounds = options.ReloadX.HasValue && options.ReloadY.HasValue &&
                               options.ReloadWidth is > 0 && options.ReloadHeight is > 0;

        if (string.IsNullOrWhiteSpace(_pendingFilePath) || !launchPrefs.FitWindowToVideo)
        {
            _composer.Chrome.UpdateMinimumSize();
            bool appliedBounds = false;
            if (hasReloadBounds)
            {
                appliedBounds = _composer.Chrome.ApplySavedBounds(
                    options.ReloadX, options.ReloadY, options.ReloadWidth, options.ReloadHeight, applySize: true);
            }
            else if (launchPrefs.RememberWindowPosition)
            {
                appliedBounds = _composer.Chrome.ApplySavedBounds(
                    launchPrefs.SavedWindowX, launchPrefs.SavedWindowY, launchPrefs.SavedWindowWidth, launchPrefs.SavedWindowHeight, applySize: true);
            }

            if (!appliedBounds)
                _composer.Chrome.ApplyFixedAutofit();
            ActivateWindowOnce(applyFallbackAutofit: false);
            return;
        }

        _isPreActivating = true;
        _hasLaunchVideoSize = false;
        _hasPreInitializedEngine = true;

        if (hasReloadBounds)
        {
            _ = _composer.Chrome.ApplySavedBounds(
                options.ReloadX, options.ReloadY, options.ReloadWidth, options.ReloadHeight, applySize: true);
        }
        else if (launchPrefs.RememberWindowPosition)
        {
            // Remembered window size takes priority over the default 80% size even when FitWindowToVideo is on.
            _ = _composer.Chrome.ApplySavedBounds(
                launchPrefs.SavedWindowX, launchPrefs.SavedWindowY, launchPrefs.SavedWindowWidth, launchPrefs.SavedWindowHeight, applySize: true);
        }

        RectInt32 outerBounds = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;
        int initW = Math.Max(1, (int)Math.Round(outerBounds.Width * WindowChromeController.DefaultAutofitFraction));
        int initH = Math.Max(1, (int)Math.Round(outerBounds.Height * WindowChromeController.DefaultAutofitFraction));
        _lastPhysicalWidthPx = initW;
        _lastPhysicalHeightPx = initH;

        try
        {
            var prefs = Program.PreferencesStore.Current;
            _composer.Engine.Initialize(initW, initH, prefs.VideoOutput, prefs.VideoProfile);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            AppLog.Fatal(nameof(MainWindow), "Failed to initialize libmpv engine", ex);
            _pendingStartupError = ex;
            _isPreActivating = false;
            ActivateWindowOnce(applyFallbackAutofit: false);
            return;
        }

        _composer.Settings.ApplyEngineCurrent();
        _composer.Shaders.ApplyDefaults();
        _composer.Volume.ApplyStartupVolume();

        _composer.Engine.FileFailed += OnLaunchFileFailed;
        _launchTimeoutTimer = DispatcherQueue.CreateTimer();
        _launchTimeoutTimer.Interval = TimeSpan.FromMilliseconds(LaunchTimeoutMs);
        _launchTimeoutTimer.IsRepeating = false;
        _launchTimeoutTimer.Tick += OnLaunchTimeoutTick;
        _launchTimeoutTimer.Start();

        string filePath = _pendingFilePath;
        _pendingFilePath = null;
        _composer.Playlist.LoadVideo(filePath, _initialReloadPositionSeconds, _initialReloadPaused);
    }

    private void OnLaunchTimeoutTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object e)
    {
        AppLog.Warn(nameof(MainWindow), $"Pre-activate video size wait timed out ({LaunchTimeoutMs}ms); showing window.");
        ActivateWindowOnce(applyFallbackAutofit: !_hasLaunchVideoSize);
    }

    private void OnSurfaceReadyTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object e) =>
        ActivateWindowOnce(applyFallbackAutofit: false);

    private void StopLaunchTimers()
    {
        if (_launchTimeoutTimer is not null)
        {
            _launchTimeoutTimer.Stop();
            _launchTimeoutTimer.Tick -= OnLaunchTimeoutTick;
            _launchTimeoutTimer = null;
        }

        if (_surfaceReadyTimer is not null)
        {
            _surfaceReadyTimer.Stop();
            _surfaceReadyTimer.Tick -= OnSurfaceReadyTick;
            _surfaceReadyTimer = null;
        }
    }

    private void OnLaunchFileFailed(string reason)
    {
        DispatcherQueue.TryEnqueue(() => ActivateWindowOnce(applyFallbackAutofit: true));
    }

    private void ActivateWindowOnce(bool applyFallbackAutofit)
    {
        if (_isClosing || _hasActivated)
            return;

        _hasActivated = true;
        _isPreActivating = false;

        StopLaunchTimers();

        _composer.Engine.FileFailed -= OnLaunchFileFailed;

        if (applyFallbackAutofit)
            _composer.Chrome.ApplyFixedAutofit();

        Activate();
        _composer.Chrome.ScheduleCursorRefresh();
        _composer.Playlist.NotifyWindowActivated();

        if (_showReloadedToast)
            _composer.Toast.Show("Reloaded");

        if (!string.IsNullOrWhiteSpace(_initialSettingsPage))
        {
            string page = _initialSettingsPage;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isClosing)
                    OpenSettings(page);
            });
        }
    }

    public void OpenFromSecondInstance(string? path)
    {
        if (_isClosing)
            return;

        if (!_hasActivated)
            ActivateWindowOnce(applyFallbackAutofit: false);

        _composer.Chrome.BringToForeground();
        if (!string.IsNullOrWhiteSpace(path))
            _composer.Playlist.LoadVideo(path);
    }

    private void VideoSwapChainPanel_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isClosing)
            return;

        _isPanelLoaded = true;
        OsdButtonState.ApplyVisualState(SubtitleTrackButton);
        OsdButtonState.ApplyVisualState(ShadersButton);
        OsdButtonState.ApplyVisualState(StatsButton);
        OsdButtonState.ApplyVisualState(SpeedButton);
        OsdButtonState.ApplyVisualState(AlwaysOnTopButton);

        if (_pendingStartupError is { } startupEx)
        {
            _pendingStartupError = null;
            _ = ShowStartupErrorAsync(startupEx);
            return;
        }

        if (_hasPreInitializedEngine)
        {
            _composer.Chrome.UpdateMinimumSize();

            if (_pendingSwapChainPtr != IntPtr.Zero)
            {
                IntPtr pendingPtr = _pendingSwapChainPtr;
                _pendingSwapChainPtr = IntPtr.Zero;
                AttachSwapChain(pendingPtr);
                Marshal.Release(pendingPtr);
            }

            UpdateCompositionSizeIfChanged();
            ApplyCurrentScale();
            RestoreKeyboardFocus();
            return;
        }

        _composer.Chrome.UpdateMinimumSize();
        if (!_composer.Chrome.HasCustomWindowSize)
            _composer.Chrome.ApplyFixedAutofit();

        if (_composer.Engine.IsInitialized)
            return;

        var (physicalW, physicalH) = GetPhysicalPanelSize();
        _lastPhysicalWidthPx = physicalW;
        _lastPhysicalHeightPx = physicalH;

        try
        {
            var prefs = Program.PreferencesStore.Current;
            _composer.Engine.Initialize(physicalW, physicalH, prefs.VideoOutput, prefs.VideoProfile);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            AppLog.Fatal(nameof(MainWindow), "Failed to initialize libmpv engine", ex);
            _ = ShowStartupErrorAsync(ex);
            return;
        }

        _composer.Settings.ApplyEngineCurrent();
        _composer.Shaders.ApplyDefaults();
        _composer.Volume.ApplyStartupVolume();

        if (!string.IsNullOrWhiteSpace(_pendingFilePath))
        {
            string filePath = _pendingFilePath;
            _pendingFilePath = null;
            _composer.Playlist.LoadVideo(filePath, _initialReloadPositionSeconds, _initialReloadPaused);
        }
        else
        {
            EmptyStatePanel.Opacity = 1;
            EmptyStatePanel.IsHitTestVisible = true;
        }

        RestoreKeyboardFocus();
    }

    private void VideoSwapChainPanel_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateCompositionSizeIfChanged();

    private void VideoSwapChainPanel_CompositionScaleChanged(SwapChainPanel sender, object args)
    {
        if (_isClosing)
            return;

        _composer.Chrome.UpdateMinimumSize();
        UpdateCompositionSizeIfChanged();
        ApplyCurrentScale();
    }

    private void VideoSwapChainPanel_Tapped(object sender, TappedRoutedEventArgs e) =>
        RestoreKeyboardFocus();

    private void VideoSwapChainPanel_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || _isShortcutsOverlayOpen)
            return;

        switch (Program.PreferencesStore.Current.DoubleClickAction)
        {
            case ClickGestureAction.Fullscreen:
                _composer.Chrome.ToggleFullscreen();
                break;
            case ClickGestureAction.PlayPause:
                _composer.Transport.TogglePlayPause();
                break;
        }
    }

    private void VideoSwapChainPanel_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        switch (Program.PreferencesStore.Current.RightClickAction)
        {
            case ClickGestureAction.ContextMenu:
                PlayerContextMenu.ShowAt(VideoSwapChainPanel, e.GetPosition(VideoSwapChainPanel));
                e.Handled = true;
                break;
            case ClickGestureAction.PlayPause:
                if (_composer.Session.HasMedia && !_isShortcutsOverlayOpen)
                    _composer.Transport.TogglePlayPause();
                e.Handled = true;
                break;
            case ClickGestureAction.Fullscreen:
                if (_composer.Session.HasMedia && !_isShortcutsOverlayOpen)
                    _composer.Chrome.ToggleFullscreen();
                e.Handled = true;
                break;
            case ClickGestureAction.Off:
                e.Handled = true;
                break;
        }
    }

    private void RootGrid_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || _isShortcutsOverlayOpen)
            return;

        if (e.OriginalSource is DependencyObject src && IsInsideFlyoutOrOverlay(src))
            return;

        var props = e.GetCurrentPoint(RootGrid).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0)
            return;

        bool shiftDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (_composer.TouchpadGestures.HandleWheelDelta(props.IsHorizontalMouseWheel, delta, shiftDown))
            e.Handled = true;
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || _isShortcutsOverlayOpen)
            return;

        if (!e.GetCurrentPoint(RootGrid).Properties.IsMiddleButtonPressed)
            return;

        switch (Program.PreferencesStore.Current.MiddleClickAction)
        {
            case ClickGestureAction.PlayPause:
                _composer.Transport.TogglePlayPause();
                e.Handled = true;
                break;
            case ClickGestureAction.Fullscreen:
                _composer.Chrome.ToggleFullscreen();
                e.Handled = true;
                break;
        }
    }

    private static bool IsInsideFlyoutOrOverlay(DependencyObject obj)
    {
        DependencyObject? cur = obj;
        while (cur is not null)
        {
            if (cur is Microsoft.UI.Xaml.Controls.Primitives.Popup or ListView or MenuFlyoutPresenter or FlyoutPresenter)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }

        return false;
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e) =>
        _composer.Drop.HandleDragOver(e);

    private async void RootGrid_Drop(object sender, DragEventArgs e) =>
        await _composer.Drop.HandleDropAsync(e);

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        Point pos = e.GetCurrentPoint(RootGrid).Position;
        // Ignore synthetic jitter fired when the title bar collapses/expands or layout updates.
        if (Math.Abs(pos.X - _lastPointerPos.X) < 1.5 && Math.Abs(pos.Y - _lastPointerPos.Y) < 1.5)
            return;

        _lastPointerPos = pos;

        bool nearTop = pos.Y <= TopBarController.ProximityHeightDip;
        bool nearBottom = pos.Y >= RootGrid.ActualHeight - OsdController.ProximityHeightDip;

        _composer.TopBar.SetPointerNearTop(nearTop);
        _composer.Osd.SetPointerNearBottom(nearBottom);
        _composer.Cursor.NotifyPointerActivity();
    }

    private void RootGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _composer.TopBar.SetPointerNearTop(false);
        _composer.Osd.SetPointerNearBottom(false);
        _composer.Cursor.ForceVisible();
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e) =>
        _composer.Keyboard.HandleKeyDown(e);

    private void OsdBar_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _composer.Osd.SetPointerInsideOsd(true);
        _composer.Cursor.ForceVisible();
    }

    private void OsdBar_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        Point pos = e.GetCurrentPoint(RootGrid).Position;
        _composer.Osd.SetPointerNearBottom(pos.Y >= RootGrid.ActualHeight - OsdController.ProximityHeightDip);
        _composer.Osd.SetPointerInsideOsd(false);
        _composer.Cursor.NotifyPointerActivity();
    }

    private void OsdTitleContainer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        _composer.Osd.UpdateTitleClip();

    private void OsdTitleContainer_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        _composer.Osd.StartMarquee();

    private void OsdTitleContainer_PointerExited(object sender, PointerRoutedEventArgs e) =>
        _composer.Osd.StopMarquee();

    private void AudioTrackFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateAudioFlyout(AudioTrackFlyout);
    }

    private void AudioDeviceFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        PopulateAudioDeviceItems(AudioDeviceFlyout.Items);
    }

    private void PopulateAudioDeviceItems(IList<MenuFlyoutItemBase> target)
    {
        target.Clear();

        string selectedDevice = Program.PreferencesStore.Current.AudioDevice;
        IReadOnlyList<AudioDeviceItem> devices = _composer.Engine.GetAudioDevices();
        bool matched = false;

        foreach (AudioDeviceItem device in devices)
        {
            string targetName = device.Name;
            string targetDesc = device.Description;
            bool isSelected = string.Equals(device.Name, selectedDevice, StringComparison.OrdinalIgnoreCase);
            if (isSelected)
                matched = true;

            var item = new ToggleMenuFlyoutItem
            {
                Text = targetDesc,
                IsChecked = isSelected
            };
            item.Click += (_, _) =>
            {
                Program.PreferencesStore.Update(p => p with { AudioDevice = targetName });
                _composer.Toast.Show($"Audio device: {targetDesc}", icon: AppIconId.Audio);
            };
            target.Add(item);
        }

        if (!matched && !string.IsNullOrWhiteSpace(selectedDevice))
        {
            target.Add(new ToggleMenuFlyoutItem
            {
                Text = $"{selectedDevice} (not connected)",
                IsChecked = true,
                IsEnabled = false
            });
        }
    }

    private void SubtitleTrackFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateSubtitleFlyout(SubtitleTrackFlyout);
    }

    private void ChapterFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateChapterFlyout(ChapterFlyout);
    }

    private void Flyout_Closed(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(false);
        _composer.Cursor.Refresh();
        RestoreKeyboardFocus();
    }

    private void ContextMenu_Closed(object sender, object e)
    {
        _composer.Osd.SetContextMenuOpen(false);
        _composer.Cursor.Refresh();
        RestoreKeyboardFocus();
    }

    private void TogglePlaylistFlyout()
    {
        if (!_composer.Session.HasMedia)
            return;

        if (PlaylistFlyout.IsOpen)
        {
            PlaylistFlyout.Hide();
            return;
        }

        WindowNativeMethods.ResetCursorToArrow();
        _composer.Chrome.ScheduleCursorRefresh();
        if (PlaylistButton.Visibility == Visibility.Visible)
            PlaylistFlyout.ShowAt(PlaylistButton);
        else
            PlaylistFlyout.ShowAt(RootGrid);
    }

    private void StatsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_composer.Session.HasMedia)
            StatsOverlay.Toggle();
        RestoreKeyboardFocus();
    }

    private void PreviousTrackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Playlist.PlayPrevious();
        RestoreKeyboardFocus();
    }

    private void SeekBackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.SeekRelative(-1);
        RestoreKeyboardFocus();
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.TogglePlayPause();
        RestoreKeyboardFocus();
    }

    private void SeekForwardButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.SeekRelative(1);
        RestoreKeyboardFocus();
    }

    private void NextTrackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Playlist.PlayNext();
        RestoreKeyboardFocus();
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Volume.ToggleMute();
        RestoreKeyboardFocus();
    }

    private static readonly double[] PlaybackSpeeds = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0];

    private void SpeedFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        PopulateSpeedItems(SpeedFlyout.Items);
    }

    private void PopulateSpeedItems(IList<MenuFlyoutItemBase> target)
    {
        target.Clear();
        foreach (double speed in PlaybackSpeeds)
        {
            double selected = speed;
            var item = new ToggleMenuFlyoutItem
            {
                Text = $"{speed:0.##}x",
                IsChecked = Math.Abs(_composer.Session.Speed - speed) < 0.01
            };
            item.Click += (_, _) =>
            {
                if (!_composer.Session.HasMedia)
                    return;

                _composer.Session.Speed = selected;
                _composer.Engine.SetSpeed(selected);
                UpdateOsdActiveIndicators();
                _composer.Toast.Show($"Speed {selected:0.##}x", icon: AppIconId.Speed);
            };
            target.Add(item);
        }
    }

    private void ScreenshotButton_Click(object sender, RoutedEventArgs e)
    {
        if (_composer.Session.HasMedia && _composer.Engine.TakeScreenshot() is string savedPath)
            _composer.Toast.Show($"Saved {savedPath}", icon: AppIconId.Screenshot);

        RestoreKeyboardFocus();
    }

    private async void BrowseEmptyState_Click(Hyperlink sender, HyperlinkClickEventArgs args)
    {
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            foreach (string ext in MediaExtensions.Video)
                picker.FileTypeFilter.Add(ext);

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || _isClosing)
                return;

            _composer.Playlist.LoadVideo(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(MainWindow), "Empty-state browse failed", ex);
        }
        finally
        {
            if (!_isClosing)
                RestoreKeyboardFocus();
        }
    }

    private void ShadersFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Shaders.PopulateItems(ShadersFlyout.Items);
    }

    private void PlaylistFlyout_Opening(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(true);
        PlaylistFlyoutBuilder.Populate(
            PlaylistListView,
            _composer.Playlist.CurrentPlaylist,
            index => _composer.Playlist.PlayAtIndex(index),
            () => PlaylistFlyout.Hide());
    }

    private void PlayerContextMenu_Opening(object sender, object e)
    {
        _composer.Osd.SetContextMenuOpen(true);
        _composer.Cursor.ForceVisible();
        WindowNativeMethods.ResetCursorToArrow();
        _composer.Chrome.ScheduleCursorRefresh(includeSettle: true);
        var prefs = Program.PreferencesStore.Current;
        var state = new PlayerContextMenuState(
            HasMedia: _composer.Session.HasMedia,
            IsPaused: _composer.Session.IsPaused,
            HasPlaylistItems: _composer.Playlist.CurrentPlaylist.HasItems,
            HasAudioTracks: _composer.Session.AudioTracks.Count > 0,
            HasSubtitleTracks: _composer.Session.SubtitleTracks.Count > 0,
            HasChapters: _composer.Session.Chapters.Count > 0,
            HasShaders: prefs.ShaderPaths.Count > 0,
            IsAlwaysOnTop: _composer.Chrome.IsAlwaysOnTop,
            IsFullscreen: _composer.Chrome.IsFullscreen);
        var actions = new PlayerContextMenuActions(
            TogglePlayPause: _composer.Transport.TogglePlayPause,
            SeekRelative: _composer.Transport.SeekRelative,
            TogglePlaylist: TogglePlaylistFlyout,
            PopulateAudioItems: _composer.Tracks.PopulateAudioItems,
            PopulateAudioDeviceItems: PopulateAudioDeviceItems,
            PopulateSubtitleItems: _composer.Tracks.PopulateSubtitleItems,
            PopulateChapterItems: _composer.Tracks.PopulateChapterItems,
            PopulateShaderItems: _composer.Shaders.PopulateItems,
            PopulateSpeedItems: PopulateSpeedItems,
            TakeScreenshot: () =>
            {
                if (_composer.Session.HasMedia && _composer.Engine.TakeScreenshot() is string savedPath)
                    _composer.Toast.Show($"Saved {savedPath}", icon: AppIconId.Screenshot);
            },
            ToggleInfo: () =>
            {
                if (_composer.Session.HasMedia)
                    StatsOverlay.Toggle();
            },
            ToggleAlwaysOnTop: ToggleAlwaysOnTop,
            ToggleFullscreen: _composer.Chrome.ToggleFullscreen,
            ToggleShortcutsOverlay: ToggleShortcutsOverlay,
            OpenSettings: () => OpenSettings(),
            CloseWindow: Close);

        PlayerContextMenuBuilder.Populate(PlayerContextMenu.Items, prefs, state, actions);
    }

    private void OnStatsVisibilityChanged(bool isOpen) => UpdateOsdActiveIndicators();

    private void UpdateOsdActiveIndicators()
    {
        bool hasMedia = _composer.Session.HasMedia;
        bool subActive = hasMedia && _composer.Session.SubtitleTracks.Any(t => t.IsSelected);
        bool audioDeviceActive = hasMedia && !string.Equals(Program.PreferencesStore.Current.AudioDevice, "auto", StringComparison.OrdinalIgnoreCase);
        bool shaderActive = hasMedia && _composer.Shaders.HasActiveShaders;
        bool statsActive = hasMedia && StatsOverlay.IsOpen;
        bool speedActive = hasMedia && Math.Abs(_composer.Session.Speed - 1.0) >= 0.01;
        bool pinActive = _composer.Chrome.IsAlwaysOnTop;

        OsdButtonState.SetIsActive(AudioDeviceButton, audioDeviceActive);
        OsdButtonState.SetIsActive(SubtitleTrackButton, subActive);
        OsdButtonState.SetIsActive(ShadersButton, shaderActive);
        OsdButtonState.SetIsActive(StatsButton, statsActive);
        OsdButtonState.SetIsActive(SpeedButton, speedActive);
        OsdButtonState.SetIsActive(AlwaysOnTopButton, pinActive);
    }

    private void ToggleAlwaysOnTop()
    {
        bool pinned = _composer.Chrome.ToggleAlwaysOnTop();
        SyncAlwaysOnTopUi(pinned);
        _composer.Toast.Show(pinned ? "Always on top: On" : "Always on top: Off");
    }

    private void SyncAlwaysOnTopUi(bool pinned)
    {
        AlwaysOnTopGlyph.Glyph = pinned ? "\uE841" : "\uE718";
        ToolTipService.SetToolTip(AlwaysOnTopButton, pinned ? "Unpin from top (T)" : "Always on top (T)");
        OsdButtonState.SetIsActive(AlwaysOnTopButton, pinned);
    }

    private void AlwaysOnTopButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleAlwaysOnTop();
        RestoreKeyboardFocus();
    }

    private void ToggleShortcutsOverlay()
    {
        if (_isShortcutsOverlayOpen)
        {
            CloseShortcutsOverlayIfOpen();
            return;
        }

        _isShortcutsOverlayOpen = true;
        _composer.Cursor.ForceVisible();
        ShortcutOverlayBuilder.Populate(ShortcutsOverlayLeft, ShortcutsOverlayRight, Program.PreferencesStore.Current);
        ShortcutsOverlayCard.IsHitTestVisible = true;
        ShortcutsOverlayCard.Opacity = 1;
    }

    private bool CloseShortcutsOverlayIfOpen()
    {
        if (!_isShortcutsOverlayOpen)
            return false;

        _isShortcutsOverlayOpen = false;
        ShortcutsOverlayCard.IsHitTestVisible = false;
        ShortcutsOverlayCard.Opacity = 0;
        RestoreKeyboardFocus();
        return true;
    }

    private void ApplyOsdButtonVisibility(Preferences prefs)
    {
        Visibility seekVis = prefs.ShowSeekButtons ? Visibility.Visible : Visibility.Collapsed;
        SeekBackButton.Visibility = seekVis;
        SeekForwardButton.Visibility = seekVis;

        AudioTrackButton.Visibility = prefs.ShowAudioButton ? Visibility.Visible : Visibility.Collapsed;
        AudioDeviceButton.Visibility = prefs.ShowAudioDeviceButton ? Visibility.Visible : Visibility.Collapsed;
        SubtitleTrackButton.Visibility = prefs.ShowSubtitleButton ? Visibility.Visible : Visibility.Collapsed;
        ChapterButton.Visibility = prefs.ShowChapterButton ? Visibility.Visible : Visibility.Collapsed;
        StatsButton.Visibility = prefs.ShowStatsButton ? Visibility.Visible : Visibility.Collapsed;

        Visibility volVis = prefs.ShowVolumeControls ? Visibility.Visible : Visibility.Collapsed;
        MuteButton.Visibility = volVis;
        VolumeSlider.Visibility = volVis;

        SpeedButton.Visibility = prefs.ShowSpeedButton ? Visibility.Visible : Visibility.Collapsed;
        ScreenshotButton.Visibility = prefs.ShowScreenshotButton ? Visibility.Visible : Visibility.Collapsed;

        // Prune removed shader paths and update libmpv if an active shader was deleted in Settings.
        _composer.Shaders.PruneRemoved(prefs.ShaderPaths);

        bool hasShaders = prefs.ShaderPaths.Count > 0;
        ShadersButton.Visibility = prefs.ShowShadersButton ? Visibility.Visible : Visibility.Collapsed;
        ShadersButton.IsEnabled = hasShaders;
        ToolTipService.SetToolTip(
            ShadersButton,
            hasShaders ? "GLSL Shaders (G)" : "No shaders imported (add in Settings)");
        PlaylistButton.Visibility = prefs.ShowPlaylistButton ? Visibility.Visible : Visibility.Collapsed;
        AlwaysOnTopButton.Visibility = prefs.ShowAlwaysOnTopButton ? Visibility.Visible : Visibility.Collapsed;
        FullscreenButton.Visibility = prefs.ShowFullscreenButton ? Visibility.Visible : Visibility.Collapsed;

        SyncAlwaysOnTopUi(_composer.Chrome.IsAlwaysOnTop);
        UpdateOsdActiveIndicators();
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Chrome.ToggleFullscreen();
        RestoreKeyboardFocus();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Chrome.Minimize();
        RestoreKeyboardFocus();
    }

    private void MaximizeRestoreButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Chrome.ToggleMaximize();
        RestoreKeyboardFocus();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void ApplyIconStyle(IconStyleMode style)
    {
        _currentIconStyle = style;
        AppIcons.Apply(AudioIconHost, AppIconId.Audio, style);
        AppIcons.Apply(SubtitleIconHost, AppIconId.Subtitles, style);
        AppIcons.Apply(ChapterIconHost, AppIconId.Chapters, style);
        AppIcons.Apply(InfoIconHost, AppIconId.Info, style);
        AppIcons.Apply(PreviousIconHost, AppIconId.Previous, style);
        AppIcons.Apply(SeekBackIconHost, AppIconId.SeekBack, style);
        AppIcons.Apply(SeekForwardIconHost, AppIconId.SeekForward, style);
        AppIcons.Apply(NextIconHost, AppIconId.Next, style);
        AppIcons.Apply(SpeedIconHost, AppIconId.Speed, style);
        AppIcons.Apply(ScreenshotIconHost, AppIconId.Screenshot, style);
        AppIcons.Apply(SettingsIconHost, AppIconId.Settings, style);
        AppIcons.Apply(
            FullscreenIconHost,
            _composer.Session.IsFullscreen ? AppIconId.FullscreenExit : AppIconId.FullscreenEnter,
            style);
    }

    public string GetStatusLine() =>
        ReloadGate.FormatStatusLine(_launchVideoOutput, _launchVideoProfile, _launchStartedUtcTicks);

    private void OpenSettings(string? initialPage = null)
    {
        if (_isClosing)
            return;

        if (_settingsWindow is not null)
        {
            if (!string.IsNullOrWhiteSpace(initialPage))
                _settingsWindow.SelectPage(initialPage);
            _settingsWindow.BringToForeground();
            return;
        }

        double scale = _composer.Chrome.GetDpiScale();
        _settingsWindow = new SettingsWindow(
            Program.PreferencesStore,
            Program.ResumeStore,
            scale,
            ownerHwnd: WindowNative.GetWindowHandle(this),
            getAudioDevices: _composer.Engine.GetAudioDevices,
            getPlayerStatuses: GetAllPlayerStatuses,
            requestReloadPids: RequestReloadPids,
            initialPage: initialPage);
        _settingsWindow.Closed += SettingsWindow_Closed;
        _settingsWindow.Activate();
    }

    private void SettingsWindow_Closed(object sender, WindowEventArgs args)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= SettingsWindow_Closed;
            _settingsWindow = null;
        }
    }

    private IReadOnlyList<PlayerStatus> GetAllPlayerStatuses()
    {
        var list = new List<PlayerStatus>
        {
            new(Environment.ProcessId, _launchVideoOutput, _launchVideoProfile, _launchStartedUtcTicks)
        };
        list.AddRange(ReloadGate.QueryAllPlayerStatuses());
        return list;
    }

    private void RequestReloadPids(IReadOnlyList<int>? pids)
    {
        string? reopenPage = _settingsWindow?.ActivePageTag;
        if (pids is null)
        {
            ReloadSelf(reloadAll: true, reopenSettingsPage: reopenPage);
            return;
        }

        bool reloadSelf = false;
        int selfPid = Environment.ProcessId;
        foreach (int pid in pids)
        {
            if (pid == selfPid)
                reloadSelf = true;
            else
                ReloadGate.SendReloadToPid(pid);
        }

        if (reloadSelf)
            ReloadSelf(reloadAll: false, reopenSettingsPage: reopenPage);
    }

    public void ReloadSelf(bool reloadAll, string? reopenSettingsPage)
    {
        if (_isClosing || _isReloading)
            return;

        _isReloading = true;

        Program.PreferencesStore.Flush();
        Program.ResumeStore.Flush();

        string? currentPath = _composer.Session.HasMedia ? _composer.Session.CurrentPath : null;
        double? currentPos = _composer.Session.HasMedia ? _composer.Session.PositionSeconds : null;
        bool isPaused = _composer.Session.HasMedia && _composer.Session.IsPaused;

        if (reloadAll)
            ReloadGate.BroadcastReloadToOthers();

        RectInt32 bounds = _composer.Chrome.GetRestoredBounds();
        bool spawned = ReloadGate.SpawnReloadProcess(
            currentPath,
            currentPos,
            isPaused,
            reopenSettingsPage,
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            _composer.Chrome.IsAlwaysOnTop);
        if (!spawned)
        {
            _isReloading = false;
            _composer.Toast.Show("Reload failed");
            return;
        }

        Close();
    }

    private void OnFileOpened(string filePath)
    {
        int version = ++_emptyStateVersion;
        EmptyStatePanel.Opacity = 0;
        EmptyStatePanel.IsHitTestVisible = false;
        var collapseTimer = DispatcherQueue.CreateTimer();
        collapseTimer.Interval = TimeSpan.FromMilliseconds(350);
        collapseTimer.IsRepeating = false;
        collapseTimer.Tick += (_, _) =>
        {
            collapseTimer.Stop();
            if (!_isClosing && _emptyStateVersion == version && _composer.Session.HasMedia)
                EmptyStatePanel.Visibility = Visibility.Collapsed;
        };
        collapseTimer.Start();

        RestoreKeyboardFocus();
        Title = $"{Path.GetFileName(filePath)} — Cero";

        _composer.Osd.SetTitle(Path.GetFileNameWithoutExtension(filePath));
        _composer.Osd.Reveal();
        _composer.TopBar.Refresh();
        _composer.Cursor.NotifyPointerActivity();
        _composer.MediaCoordinator.SyncState();
    }

    private void OnResetToEmptyState()
    {
        _emptyStateVersion++;
        EmptyStatePanel.Visibility = Visibility.Visible;
        EmptyStatePanel.Opacity = 1;
        EmptyStatePanel.IsHitTestVisible = true;
        Title = "Cero";

        StatsOverlay.Hide();
        _composer.Timeline.Reset();
        _composer.Chrome.ClearVideoAspectRatio();
        _composer.Osd.SetTitle("Cero");
        _composer.Osd.HideImmediate();
        _composer.TopBar.ResetForEmptyState();
        _composer.Cursor.ForceVisible();
        _composer.Tracks.UpdateButtonStates();
        _composer.MediaCoordinator.SyncState();
        UpdateOsdActiveIndicators();
    }

    private void OnSwapChainChanged(IntPtr swapChainPtr)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || swapChainPtr == _currentSwapChainPtr)
                return;

            if (!_isPanelLoaded)
            {
                if (_pendingSwapChainPtr != swapChainPtr)
                {
                    if (swapChainPtr != IntPtr.Zero)
                        Marshal.AddRef(swapChainPtr);
                    ReleaseSwapChainPtr(ref _pendingSwapChainPtr);
                    _pendingSwapChainPtr = swapChainPtr;
                }
                return;
            }

            AttachSwapChain(swapChainPtr);
        });
    }

    private void AttachSwapChain(IntPtr swapChainPtr)
    {
        if (swapChainPtr == IntPtr.Zero)
        {
            int detachHr = SwapChainBinder.Detach(VideoSwapChainPanel);
            if (detachHr < 0)
                AppLog.Warn(LogLayer.Native, nameof(MainWindow), $"SwapChainBinder.Detach failed (HRESULT 0x{detachHr:X8})");
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
            return;
        }

        int hr = SwapChainBinder.Attach(VideoSwapChainPanel, swapChainPtr);
        if (hr >= 0)
        {
            // Retain our own COM reference while _currentSwapChainPtr is held for ApplyScale / teardown.
            Marshal.AddRef(swapChainPtr);
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
            _currentSwapChainPtr = swapChainPtr;
            ApplyCurrentScale();
        }
        else
        {
            AppLog.Error(LogLayer.Native, nameof(MainWindow), $"SwapChainBinder.Attach failed (HRESULT 0x{hr:X8})");
        }
    }

    private static void ReleaseSwapChainPtr(ref IntPtr ptr)
    {
        IntPtr previous = ptr;
        ptr = IntPtr.Zero;
        if (previous != IntPtr.Zero)
            Marshal.Release(previous);
    }

    private void OnVideoSizeChanged(int displayWidth, int displayHeight)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing)
                return;

            var targetClient = _composer.Chrome.SetVideoSize(displayWidth, displayHeight);
            _hasLaunchVideoSize = true;

            if (targetClient is { } size)
            {
                _lastPhysicalWidthPx = size.Width;
                _lastPhysicalHeightPx = size.Height;
                _composer.Engine.SetCompositionSizeSync(size.Width, size.Height);
            }

            if (_isPreActivating && !_hasActivated)
            {
                if (targetClient is not null)
                    ScheduleSurfaceReadyActivation();
                else
                    ActivateWindowOnce(applyFallbackAutofit: false);
            }
        });
    }

    private void ScheduleSurfaceReadyActivation()
    {
        if (_surfaceReadyTimer is not null)
            return;

        if (_launchTimeoutTimer is not null)
        {
            _launchTimeoutTimer.Stop();
            _launchTimeoutTimer.Tick -= OnLaunchTimeoutTick;
            _launchTimeoutTimer = null;
        }

        // Fixed settle window so libmpv can present the resized composition frame before activation.
        _surfaceReadyTimer = DispatcherQueue.CreateTimer();
        _surfaceReadyTimer.Interval = TimeSpan.FromMilliseconds(SurfaceReadyDelayMs);
        _surfaceReadyTimer.IsRepeating = false;
        _surfaceReadyTimer.Tick += OnSurfaceReadyTick;
        _surfaceReadyTimer.Start();
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        _composer.Session.IsFullscreen = isFullscreen;
        AppIcons.Apply(
            FullscreenIconHost,
            isFullscreen ? AppIconId.FullscreenExit : AppIconId.FullscreenEnter,
            _currentIconStyle);

        // Keep all three caption buttons visible and functional in fullscreen.
        MinimizeButton.Visibility = Visibility.Visible;
        MaximizeRestoreButton.Visibility = Visibility.Visible;
        UpdateMaximizeRestoreGlyph();
    }

    private void OnMaximizedChanged(bool isMaximized)
    {
        _isMaximized = isMaximized;
        UpdateMaximizeRestoreGlyph();
    }

    private void UpdateMaximizeRestoreGlyph()
    {
        bool showRestore = _composer.Session.IsFullscreen || _isMaximized;
        MaximizeRestoreGlyph.Glyph = showRestore ? "\uE923" : "\uE922";
        ToolTipService.SetToolTip(MaximizeRestoreButton, showRestore ? "Restore" : "Maximize");
    }

    private void MainWindow_Activated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        _isWindowActive = args.WindowActivationState != Microsoft.UI.Xaml.WindowActivationState.Deactivated;
        if (!_isWindowActive)
        {
            _composer.Cursor.ForceVisible();
            _composer.Timeline.HidePreview();
        }
        else
        {
            _composer.Cursor.Refresh();
            _composer.Chrome.ScheduleCursorRefresh(includeSettle: true);
        }
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        _composer.Osd.ApplyScrimTheme();
        _composer.TopBar.ApplyScrimTheme();
    }

    private void ApplyCurrentScale()
    {
        if (_isClosing || _currentSwapChainPtr == IntPtr.Zero)
            return;

        int hr = SwapChainBinder.ApplyScale(
            _currentSwapChainPtr,
            VideoSwapChainPanel.CompositionScaleX,
            VideoSwapChainPanel.CompositionScaleY);
        if (hr < 0)
            AppLog.Warn(LogLayer.Native, nameof(MainWindow), $"SwapChainBinder.ApplyScale failed (HRESULT 0x{hr:X8})");
    }

    private void UpdateCompositionSizeIfChanged()
    {
        if (!_composer.Engine.IsInitialized || _isClosing)
            return;

        var (physicalW, physicalH) = GetPhysicalPanelSize();
        if (physicalW == _lastPhysicalWidthPx && physicalH == _lastPhysicalHeightPx)
            return;

        _lastPhysicalWidthPx = physicalW;
        _lastPhysicalHeightPx = physicalH;
        _composer.Engine.SetCompositionSize(physicalW, physicalH);
    }

    private (int PhysicalWidthPx, int PhysicalHeightPx) GetPhysicalPanelSize()
    {
        double scaleX = VideoSwapChainPanel.CompositionScaleX > 0 ? VideoSwapChainPanel.CompositionScaleX : 1.0;
        double scaleY = VideoSwapChainPanel.CompositionScaleY > 0 ? VideoSwapChainPanel.CompositionScaleY : 1.0;
        return (
            Math.Max(1, (int)Math.Round(VideoSwapChainPanel.ActualWidth * scaleX)),
            Math.Max(1, (int)Math.Round(VideoSwapChainPanel.ActualHeight * scaleY)));
    }

    private void RestoreKeyboardFocus() => RootGrid.Focus(FocusState.Programmatic);

    private async Task ShowStartupErrorAsync(Exception ex)
    {
        OnResetToEmptyState();

        try
        {
            if (RootGrid.XamlRoot is null)
                return;

            string message = ex is DllNotFoundException or EntryPointNotFoundException
                ? "libmpv-2.dll was not found or is an incompatible version. Place the 64-bit libmpv-2.dll next to Cero.exe and restart."
                : $"The media engine failed to start: {ex.Message}";

            var dialog = new ContentDialog
            {
                Title = "Cero couldn't start playback",
                Content = message,
                CloseButtonText = "OK",
                XamlRoot = RootGrid.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch (Exception dialogEx)
        {
            AppLog.Error(nameof(MainWindow), "Failed to show startup error dialog", dialogEx);
        }
    }

    private void MainWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args) =>
        BeginShutdown("Closing");

    private void MainWindow_Closed(object sender, WindowEventArgs args) =>
        BeginShutdown("Closed");

    private void BeginShutdown(string trigger)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        AppWindow.Closing -= MainWindow_Closing;
        Closed -= MainWindow_Closed;
        Activated -= MainWindow_Activated;
        RootGrid.ActualThemeChanged -= OnActualThemeChanged;

        if (!_isReloading && Program.PreferencesStore.Current.RememberWindowPosition)
        {
            RectInt32 bounds = _composer.Chrome.GetRestoredBounds();
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                Program.PreferencesStore.Update(p => p with
                {
                    SavedWindowX = bounds.X,
                    SavedWindowY = bounds.Y,
                    SavedWindowWidth = bounds.Width,
                    SavedWindowHeight = bounds.Height
                });
            }
        }

        StopLaunchTimers();

        _composer.Engine.FileFailed -= OnLaunchFileFailed;

        ReloadGate.Shutdown();

        if (_settingsWindow is not null)
        {
            SettingsWindow toClose = _settingsWindow;
            _settingsWindow = null;
            toClose.Closed -= SettingsWindow_Closed;
            toClose.Close();
        }

        _composer.Engine.SwapChainChanged -= OnSwapChainChanged;
        _composer.Engine.VideoSizeChanged -= OnVideoSizeChanged;
        _composer.Chrome.FullscreenChanged -= OnFullscreenChanged;
        _composer.Chrome.MaximizedChanged -= OnMaximizedChanged;
        _composer.Session.StateChanged -= UpdateOsdActiveIndicators;
        StatsOverlay.VisibilityChanged -= OnStatsVisibilityChanged;

        ReleaseSwapChainPtr(ref _pendingSwapChainPtr);

        // Detach SwapChainPanel while live and before Engine.Dispose() shuts down libmpv/d3d11.
        if (_currentSwapChainPtr != IntPtr.Zero)
        {
            int detachHr = SwapChainBinder.Detach(VideoSwapChainPanel);
            if (detachHr < 0)
                AppLog.Warn(LogLayer.Native, nameof(MainWindow), $"SwapChainBinder.Detach returned HRESULT 0x{detachHr:X8}");
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
        }

        _composer.Dispose();
    }
}
