using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Cero.App.Controllers;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.Core.Diagnostics;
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

public sealed partial class MainWindow
{
    private void OnStatsVisibilityChanged(bool isOpen) => UpdateOsdActiveIndicators();

    private void OnSessionStateChanged()
    {
        UpdateOsdActiveIndicators();
        SyncMiniPlayerControls();
    }

    private void SyncMiniPlayerControls()
    {
        MiniPlayPauseGlyph.Glyph = _composer.Session.IsPaused ? "\uE768" : "\uE769";
        MiniPrevButton.IsEnabled = _composer.Session.CanPrevious;
        MiniNextButton.IsEnabled = _composer.Session.CanNext;
    }

    private void UpdateOsdActiveIndicators()
    {
        bool hasMedia = _composer.Session.HasMedia;
        bool subActive = hasMedia && _composer.Session.SubtitleTracks.Any(t => t.IsSelected);
        bool audioDeviceActive = hasMedia && !string.Equals(Program.PreferencesStore.Current.AudioDevice, "auto", StringComparison.OrdinalIgnoreCase);
        bool shaderActive = hasMedia && _composer.Shaders.HasActiveShaders;
        bool statsActive = hasMedia && StatsOverlay.IsOpen;
        bool speedActive = hasMedia && Math.Abs(_composer.Session.Speed - 1.0) >= 0.01;
        bool loopActive = hasMedia && _composer.Session.IsLoopingFile;
        bool pinActive = _composer.Chrome.IsAlwaysOnTop;

        OsdButtonState.SetIsActive(AudioDeviceButton, audioDeviceActive);
        OsdButtonState.SetIsActive(SubtitleTrackButton, subActive);
        OsdButtonState.SetIsActive(ShadersButton, shaderActive);
        OsdButtonState.SetIsActive(StatsButton, statsActive);
        OsdButtonState.SetIsActive(SpeedButton, speedActive);
        OsdButtonState.SetIsActive(LoopButton, loopActive);
        ToolTipService.SetToolTip(LoopButton, loopActive ? "Loop file: On (L)" : "Loop file (L)");
        OsdButtonState.SetIsActive(MiniPlayerButton, _composer.Chrome.IsCompactOverlay);
        OsdButtonState.SetIsActive(AlwaysOnTopButton, pinActive);
    }

    private void ToggleLoopFile()
    {
        if (!_composer.Session.HasMedia)
            return;

        bool next = !_composer.Session.IsLoopingFile;
        _composer.Session.IsLoopingFile = next;
        _composer.Engine.SetProperty("loop-file", next ? "inf" : "no");
        UpdateOsdActiveIndicators();
        _composer.Toast.Show(next ? "Loop file: On" : "Loop file: Off");
    }

    private void LoopButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleLoopFile();
        RestoreKeyboardFocus();
    }

    private void MiniPlayerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_composer.Session.HasMedia || _composer.Chrome.IsCompactOverlay)
            ToggleCompactOverlay();
        RestoreKeyboardFocus();
    }

    private void ExitMiniPlayerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_composer.Chrome.IsCompactOverlay)
            ToggleCompactOverlay();
        RestoreKeyboardFocus();
    }

    private void OnOsdVisibilityChangedForMini(bool isVisible)
    {
        bool show = _composer.Chrome.IsCompactOverlay && isVisible;
        MiniCenterControls.Opacity = show ? 1 : 0;
        MiniCenterControls.IsHitTestVisible = show;
    }

    private void TakeScreenshot()
    {
        if (!_composer.Session.HasMedia)
            return;

        Preferences prefs = Program.PreferencesStore.Current;
        if (_composer.Engine.TakeScreenshot(prefs.ScreenshotDirectory, prefs.ScreenshotFormat, prefs.ScreenshotIncludeSubtitles) is string savedPath)
            _composer.Toast.Show($"Saved {savedPath}", icon: AppIconId.Screenshot);
        else
            _composer.Toast.Show("Screenshot failed — check save folder", icon: AppIconId.Screenshot);
    }

    private void ToggleAlwaysOnTop()
    {
        if (_composer.Chrome.IsCompactOverlay)
            return;

        bool pinned = _composer.Chrome.ToggleAlwaysOnTop();
        SyncAlwaysOnTopUi(pinned);
        _composer.Toast.Show(pinned ? "Always on top: On" : "Always on top: Off");
    }

    private void ToggleCompactOverlay()
    {
        bool next = !_composer.Chrome.IsCompactOverlay;
        _composer.Chrome.SetCompactOverlay(next);
        _composer.Toast.Show(next ? "Mini player: On" : "Mini player: Off");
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
        LoopButton.Visibility = prefs.ShowLoopButton ? Visibility.Visible : Visibility.Collapsed;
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
        MiniPlayerButton.Visibility = prefs.ShowMiniPlayerButton ? Visibility.Visible : Visibility.Collapsed;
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


    private void OnSwapChainChanged(IntPtr swapChainPtr)
    {
        // Retain a COM reference on the mpv event thread before crossing to the UI thread
        // so libmpv replacing or destroying the swap chain cannot leave a dangling pointer.
        if (swapChainPtr != IntPtr.Zero)
            Marshal.AddRef(swapChainPtr);

        bool enqueued = DispatcherQueue.TryEnqueue(() =>
        {
            try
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
            }
            finally
            {
                if (swapChainPtr != IntPtr.Zero)
                    Marshal.Release(swapChainPtr);
            }
        });

        if (!enqueued && swapChainPtr != IntPtr.Zero)
            Marshal.Release(swapChainPtr);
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
                _hasPendingCompositionResize = false;
                _compositionResizeTimer?.Stop();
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

        // Keep all three caption buttons visible and functional in fullscreen; hide Min/Max in CompactOverlay.
        bool isCompact = _composer.Chrome.IsCompactOverlay;
        MinimizeButton.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        MaximizeRestoreButton.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        UpdateMaximizeRestoreGlyph();
    }

    private void OnCompactOverlayChanged(bool isCompact)
    {
        _composer.Session.IsCompactOverlay = isCompact;
        _composer.Timeline.SetCompactMode(isCompact);
        _composer.Osd.SetCompactMode(isCompact);
        _composer.TopBar.SetCompactMode(isCompact);
        MinimizeButton.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        MaximizeRestoreButton.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        UpdateMaximizeRestoreGlyph();
        UpdateOsdActiveIndicators();
        SyncMiniPlayerControls();
        ApplyMiniSliderNeutralTheme(isCompact);

        MiniCenterControls.Visibility = isCompact ? Visibility.Visible : Visibility.Collapsed;
        bool showMini = isCompact && _composer.Osd.IsVisible;
        MiniCenterControls.Opacity = showMini ? 1 : 0;
        MiniCenterControls.IsHitTestVisible = showMini;
        ExitMiniPlayerButton.Visibility = isCompact ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly SolidColorBrush _timelineAccentBrush = new();
    private readonly SolidColorBrush _timelineAccentHoverBrush = new();
    private readonly SolidColorBrush _timelineAccentPressedBrush = new();
    private readonly SolidColorBrush _timelineTrackBrush = new();
    private readonly SolidColorBrush _timelineTrackHoverBrush = new();
    private readonly SolidColorBrush _timelineTrackPressedBrush = new();
    private readonly SolidColorBrush _timelineOuterThumbBrush = new();

    private void InitializeTimelineSliderBrushes()
    {
        TimelineSlider.Resources["SliderTrackValueFill"] = _timelineAccentBrush;
        TimelineSlider.Resources["SliderThumbBackground"] = _timelineAccentBrush;
        TimelineSlider.Resources["SliderTrackValueFillPointerOver"] = _timelineAccentHoverBrush;
        TimelineSlider.Resources["SliderThumbBackgroundPointerOver"] = _timelineAccentHoverBrush;
        TimelineSlider.Resources["SliderTrackValueFillPressed"] = _timelineAccentPressedBrush;
        TimelineSlider.Resources["SliderThumbBackgroundPressed"] = _timelineAccentPressedBrush;

        TimelineSlider.Resources["SliderTrackFill"] = _timelineTrackBrush;
        TimelineSlider.Resources["SliderTrackFillPointerOver"] = _timelineTrackHoverBrush;
        TimelineSlider.Resources["SliderTrackFillPressed"] = _timelineTrackPressedBrush;
        TimelineSlider.Resources["SliderOuterThumbBackground"] = _timelineOuterThumbBrush;
        ApplyMiniSliderNeutralTheme(isCompact: false);
    }

    private void ApplyMiniSliderNeutralTheme(bool isCompact)
    {
        global::Windows.UI.Color accent;
        if (isCompact)
        {
            accent = global::Windows.UI.Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF);
            _timelineAccentBrush.Color = accent;
            _timelineAccentHoverBrush.Color = global::Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
            _timelineAccentPressedBrush.Color = global::Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
            _timelineOuterThumbBrush.Color = global::Windows.UI.Color.FromArgb(0xFF, 0x2A, 0x2A, 0x2A);
        }
        else
        {
            accent =
                Application.Current?.Resources is ResourceDictionary resources &&
                resources.TryGetValue("PlayerAccentBrush", out object value) &&
                value is SolidColorBrush brush
                    ? brush.Color
                    : global::Windows.UI.Color.FromArgb(0xFF, 0x6C, 0xC0, 0x4A);
            _timelineAccentBrush.Color = accent;
            _timelineAccentHoverBrush.Color = ShadeColor(accent, 0.18);
            _timelineAccentPressedBrush.Color = ShadeColor(accent, -0.15);
            _timelineOuterThumbBrush.Color = global::Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x3A, 0x3A);
        }

        _timelineTrackBrush.Color = global::Windows.UI.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF);
        _timelineTrackHoverBrush.Color = global::Windows.UI.Color.FromArgb(0x77, 0xFF, 0xFF, 0xFF);
        _timelineTrackPressedBrush.Color = global::Windows.UI.Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF);
    }

    private static global::Windows.UI.Color ShadeColor(global::Windows.UI.Color c, double delta)
    {
        static byte Blend(byte channel, double amount) => amount >= 0
            ? (byte)Math.Clamp(Math.Round(channel + (255 - channel) * amount), 0, 255)
            : (byte)Math.Clamp(Math.Round(channel * (1.0 + amount)), 0, 255);

        return global::Windows.UI.Color.FromArgb(c.A, Blend(c.R, delta), Blend(c.G, delta), Blend(c.B, delta));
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
            _composer.Keyboard.CancelSpaceHold();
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
        ApplyMiniSliderNeutralTheme(_composer.Chrome.IsCompactOverlay);
        ShortcutsOverlay.InvalidateCache();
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

    private const int CompositionResizeThrottleMs = 33;

    private void UpdateCompositionSizeIfChanged()
    {
        if (!_composer.Engine.IsInitialized || _isClosing)
            return;

        var (physicalW, physicalH) = GetPhysicalPanelSize();
        if (_compositionResizeTimer is { IsRunning: true })
        {
            if (physicalW == _lastPhysicalWidthPx && physicalH == _lastPhysicalHeightPx)
            {
                _hasPendingCompositionResize = false;
                return;
            }

            _pendingPhysicalWidthPx = physicalW;
            _pendingPhysicalHeightPx = physicalH;
            _hasPendingCompositionResize = true;
            return;
        }

        if (physicalW == _lastPhysicalWidthPx && physicalH == _lastPhysicalHeightPx)
            return;

        _hasPendingCompositionResize = false;
        _lastPhysicalWidthPx = physicalW;
        _lastPhysicalHeightPx = physicalH;
        _composer.Engine.SetCompositionSize(physicalW, physicalH);
        StartCompositionResizeThrottle();
    }

    private void StartCompositionResizeThrottle()
    {
        if (_compositionResizeTimer is null)
        {
            _compositionResizeTimer = DispatcherQueue.CreateTimer();
            _compositionResizeTimer.Interval = TimeSpan.FromMilliseconds(CompositionResizeThrottleMs);
            _compositionResizeTimer.IsRepeating = false;
            _compositionResizeTimer.Tick += OnCompositionResizeTick;
        }

        _compositionResizeTimer.Start();
    }

    private void OnCompositionResizeTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object e)
    {
        sender.Stop();
        if (_isClosing || !_composer.Engine.IsInitialized || !_hasPendingCompositionResize)
            return;

        _hasPendingCompositionResize = false;
        if (_pendingPhysicalWidthPx == _lastPhysicalWidthPx && _pendingPhysicalHeightPx == _lastPhysicalHeightPx)
            return;

        _lastPhysicalWidthPx = _pendingPhysicalWidthPx;
        _lastPhysicalHeightPx = _pendingPhysicalHeightPx;
        _composer.Engine.SetCompositionSize(_lastPhysicalWidthPx, _lastPhysicalHeightPx);
        sender.Start();
    }

    private (int PhysicalWidthPx, int PhysicalHeightPx) GetPhysicalPanelSize()
    {
        double scaleX = VideoSwapChainPanel.CompositionScaleX > 0 ? VideoSwapChainPanel.CompositionScaleX : 1.0;
        double scaleY = VideoSwapChainPanel.CompositionScaleY > 0 ? VideoSwapChainPanel.CompositionScaleY : 1.0;
        return (
            Math.Max(1, (int)Math.Ceiling((VideoSwapChainPanel.ActualWidth * scaleX) - 1e-6)),
            Math.Max(1, (int)Math.Ceiling((VideoSwapChainPanel.ActualHeight * scaleY) - 1e-6)));
    }

}
