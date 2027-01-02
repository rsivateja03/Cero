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
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _switchRevealTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _emptyStateCollapseTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _compositionResizeTimer;
    private SettingsWindow? _settingsWindow;
    private Exception? _pendingStartupError;
    private string? _pendingFilePath;
    private IntPtr _currentSwapChainPtr;
    private IntPtr _pendingSwapChainPtr;
    private bool _awaitingSwitchFileLoaded;
    private bool _isSwitchCurtainActive;
    private int _switchCurtainGeneration;
    private int _lastPhysicalWidthPx;
    private int _lastPhysicalHeightPx;
    private int _pendingPhysicalWidthPx;
    private int _pendingPhysicalHeightPx;
    private bool _hasPendingCompositionResize;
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
        InitializeTimelineSliderBrushes();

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
            topBarEdgeScrim: TopBarEdgeScrim,
            topBarSurface: TopBarSurface,
            topBarDragArea: TopBarDragArea,
            topBarCaptionPill: TopBarCaptionPill,
            minimizeButton: MinimizeButton,
            maximizeRestoreButton: MaximizeRestoreButton,
            closeButton: CloseButton,
            osdBar: OsdBar,
            osdEdgeScrim: OsdEdgeScrim,
            osdTitleRow: OsdTitleRow,
            osdTimelineRow: OsdTimelineRow,
            osdBottomControlsRow: OsdBottomControlsRow,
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
            seekPreviewThumbHost: SeekPreviewThumbHost,
            seekPreviewSwapChainPanel: SeekPreviewSwapChainPanel,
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
            onFileSwitching: BeginVideoSwitchCurtain,
            onResetToEmptyState: OnResetToEmptyState,
            applyOsdButtonVisibility: ApplyOsdButtonVisibility,
            applyIconStyle: ApplyIconStyle,
            togglePlaylist: TogglePlaylistFlyout,
            toggleLoopFile: ToggleLoopFile,
            takeScreenshot: TakeScreenshot,
            onShadersChanged: UpdateOsdActiveIndicators,
            toggleAlwaysOnTop: ToggleAlwaysOnTop,
            toggleCompactOverlay: ToggleCompactOverlay,
            shortcutsOverlay: ShortcutsOverlay,
            openFile: OpenFileDialog,
            openSettings: () => OpenSettings(),
            restoreFocus: RestoreKeyboardFocus);

        _composer.Engine.SwapChainChanged += OnSwapChainChanged;
        _composer.Engine.VideoSizeChanged += OnVideoSizeChanged;
        _composer.Engine.FileLoaded += OnSwitchFileLoaded;
        _composer.Engine.PlaybackRestarted += OnSwitchPlaybackRestarted;
        _composer.Engine.FileFailed += OnSwitchFileFailed;
        _composer.Chrome.FullscreenChanged += OnFullscreenChanged;
        _composer.Chrome.CompactOverlayChanged += OnCompactOverlayChanged;
        _composer.Chrome.MaximizedChanged += OnMaximizedChanged;
        _composer.Chrome.SystemSuspending += OnSystemSuspending;
        _composer.Session.StateChanged += OnSessionStateChanged;
        _composer.Osd.VisibilityChanged += OnOsdVisibilityChangedForMini;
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
            // Remembered window size takes priority over the default 85% size even when FitWindowToVideo is on.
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
        _switchRevealTimer?.Stop();
        if (_switchRevealTimer is not null)
        {
            _switchRevealTimer.Tick -= OnSwitchRevealTimeout;
            _switchRevealTimer = null;
        }

        _emptyStateCollapseTimer?.Stop();
        if (_emptyStateCollapseTimer is not null)
        {
            _emptyStateCollapseTimer.Tick -= OnEmptyStateCollapseTick;
            _emptyStateCollapseTimer = null;
        }

        _hasPendingCompositionResize = false;
        _compositionResizeTimer?.Stop();
        if (_compositionResizeTimer is not null)
        {
            _compositionResizeTimer.Tick -= OnCompositionResizeTick;
            _compositionResizeTimer = null;
        }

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
        OsdButtonState.ApplyVisualState(AudioDeviceButton);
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


    private void OnFileOpened(string filePath)
    {
        EmptyStatePanel.Opacity = 0;
        EmptyStatePanel.IsHitTestVisible = false;
        _emptyStateCollapseTimer ??= DispatcherQueue.CreateTimer();
        _emptyStateCollapseTimer.Stop();
        _emptyStateCollapseTimer.Interval = TimeSpan.FromMilliseconds(350);
        _emptyStateCollapseTimer.IsRepeating = false;
        _emptyStateCollapseTimer.Tick -= OnEmptyStateCollapseTick;
        _emptyStateCollapseTimer.Tick += OnEmptyStateCollapseTick;
        _emptyStateCollapseTimer.Start();

        RestoreKeyboardFocus();
        Title = $"{Path.GetFileName(filePath)} — Cero";

        _composer.Osd.SetTitle(Path.GetFileNameWithoutExtension(filePath));
        _composer.Keyboard.CancelSpaceHold(restoreSpeed: false);
        _composer.Osd.Reveal();
        _composer.TopBar.Refresh();
        _composer.Cursor.NotifyPointerActivity();
        _composer.MediaCoordinator.SyncState();
    }

    private void OnSystemSuspending()
    {
        if (!_isClosing && _composer.Session.HasMedia && !_composer.Session.IsPaused)
            _composer.Transport.SetPaused(true);
    }

    private void BeginVideoSwitchCurtain()
    {
        if (_isClosing)
            return;

        Interlocked.Increment(ref _switchCurtainGeneration);
        Volatile.Write(ref _awaitingSwitchFileLoaded, true);
        Volatile.Write(ref _isSwitchCurtainActive, true);
        VideoTransitionCurtain.Visibility = Visibility.Visible;

        _switchRevealTimer?.Stop();
        _switchRevealTimer ??= DispatcherQueue.CreateTimer();
        _switchRevealTimer.Interval = TimeSpan.FromMilliseconds(1500);
        _switchRevealTimer.IsRepeating = false;
        _switchRevealTimer.Tick -= OnSwitchRevealTimeout;
        _switchRevealTimer.Tick += OnSwitchRevealTimeout;
        _switchRevealTimer.Start();
    }

    private void OnSwitchRevealTimeout(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object e)
    {
        sender.Stop();
        HideVideoSwitchCurtain();
    }

    private void OnSwitchFileLoaded() =>
        Volatile.Write(ref _awaitingSwitchFileLoaded, false);

    private void OnSwitchPlaybackRestarted()
    {
        if (!Volatile.Read(ref _isSwitchCurtainActive) || Volatile.Read(ref _awaitingSwitchFileLoaded))
            return;

        int gen = Volatile.Read(ref _switchCurtainGeneration);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (gen == Volatile.Read(ref _switchCurtainGeneration))
                HideVideoSwitchCurtain();
        });
    }

    private void OnSwitchFileFailed(string _)
    {
        int gen = Volatile.Read(ref _switchCurtainGeneration);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (gen == Volatile.Read(ref _switchCurtainGeneration))
                HideVideoSwitchCurtain();
        });
    }

    private void HideVideoSwitchCurtain()
    {
        Volatile.Write(ref _awaitingSwitchFileLoaded, false);
        Volatile.Write(ref _isSwitchCurtainActive, false);
        _switchRevealTimer?.Stop();
        if (!_isClosing)
            VideoTransitionCurtain.Visibility = Visibility.Collapsed;
    }

    private void OnEmptyStateCollapseTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object e)
    {
        sender.Stop();
        if (!_isClosing && _composer.Session.HasMedia)
            EmptyStatePanel.Visibility = Visibility.Collapsed;
    }

    private void OnResetToEmptyState()
    {
        HideVideoSwitchCurtain();
        _emptyStateCollapseTimer?.Stop();
        EmptyStatePanel.Visibility = Visibility.Visible;
        EmptyStatePanel.Opacity = 1;
        EmptyStatePanel.IsHitTestVisible = true;
        Title = "Cero";

        StatsOverlay.Hide();
        _composer.Transport.ReleaseAwakeLock();
        _composer.Keyboard.CancelSpaceHold(restoreSpeed: false);
        _composer.Session.IsLoopingFile = false;
        if (_composer.Engine.IsInitialized)
            _composer.Engine.SetProperty("loop-file", "no");
        if (_composer.Chrome.IsCompactOverlay)
            _composer.Chrome.SetCompactOverlay(false);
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
        _switchRevealTimer?.Stop();
        if (_switchRevealTimer is not null)
        {
            _switchRevealTimer.Tick -= OnSwitchRevealTimeout;
            _switchRevealTimer = null;
        }

        _emptyStateCollapseTimer?.Stop();
        if (_emptyStateCollapseTimer is not null)
        {
            _emptyStateCollapseTimer.Tick -= OnEmptyStateCollapseTick;
            _emptyStateCollapseTimer = null;
        }

        _hasPendingCompositionResize = false;
        _compositionResizeTimer?.Stop();
        if (_compositionResizeTimer is not null)
        {
            _compositionResizeTimer.Tick -= OnCompositionResizeTick;
            _compositionResizeTimer = null;
        }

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
        _composer.Engine.FileLoaded -= OnSwitchFileLoaded;
        _composer.Engine.PlaybackRestarted -= OnSwitchPlaybackRestarted;
        _composer.Engine.FileFailed -= OnSwitchFileFailed;
        _composer.Chrome.FullscreenChanged -= OnFullscreenChanged;
        _composer.Chrome.CompactOverlayChanged -= OnCompactOverlayChanged;
        _composer.Chrome.MaximizedChanged -= OnMaximizedChanged;
        _composer.Chrome.SystemSuspending -= OnSystemSuspending;
        _composer.Session.StateChanged -= OnSessionStateChanged;
        _composer.Osd.VisibilityChanged -= OnOsdVisibilityChangedForMini;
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
