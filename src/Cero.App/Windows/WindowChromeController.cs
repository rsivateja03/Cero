using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Native.Win32;
using Windows.Graphics;
using WinRT.Interop;

namespace Cero.App.Windows;

/// <summary>Owns presenter, autofit, aspect-ratio fitting, WM_SIZING drag lock, fullscreen, foreground restore, and non-client Win32 cursor refresh.</summary>
public sealed class WindowChromeController : IDisposable
{
    private const double MinWindowWidthDip = 600.0;
    private const double MinWindowHeightDip = 280.0;
    private const int CursorSettleDelayMs = 50;
    private const nuint SubclassId = 0x4345524F; // 'CERO'

    private readonly Window _window;
    private readonly OverlappedPresenter _overlapped;
    private readonly uint _taskbarButtonCreatedMsg;
    private IntPtr _hwnd;
    private IntPtr _gcHandlePtr;
    private IntPtr _powerNotifyHandle;
    private bool _sessionNotifyRegistered;
    private bool _hasUserMovedWindow;
    private bool _hasCustomWindowSize;
    private double? _manualBoxFraction;
    private bool _wasMaximizedBeforeFullscreen;
    private bool _wasMaximizedBeforeCompact;
    private bool _hasCompactRestoreBounds;
    private RectInt32 _compactRestoreBounds;
    private bool _isSwitchingPresenter;
    private bool _fitWindowToVideo;
    private double _videoAspectRatio;
    private RectInt32 _lastRestoredBounds;
    private bool _hasRestoredBounds;
    private bool _lastIsMaximized;
    private bool _cursorRefreshQueued;
    private DispatcherTimer? _cursorSettleTimer;
    private bool _disposed;

    public event Action? TaskbarButtonCreated;
    public event Action<uint>? TaskbarButtonClicked;
    public event Action? SystemSuspending;
    public Action<IntPtr>? RawInputHandler { get; set; }

    public const double DefaultAutofitFraction = 0.85;
    public bool FitWindowToVideo => _fitWindowToVideo;
    public bool HasCustomWindowSize => _hasCustomWindowSize;
    public bool IsFullscreen => _window.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    public bool IsCompactOverlay => _window.AppWindow.Presenter.Kind == AppWindowPresenterKind.CompactOverlay;
    public bool IsMaximized => _overlapped.State == OverlappedPresenterState.Maximized;
    public bool IsAlwaysOnTop => !_disposed && _overlapped.IsAlwaysOnTop;

    public void SetAlwaysOnTop(bool enabled)
    {
        if (_disposed || IsCompactOverlay)
            return;

        if (_overlapped.IsAlwaysOnTop != enabled)
            _overlapped.IsAlwaysOnTop = enabled;
    }

    public bool ToggleAlwaysOnTop()
    {
        if (_disposed || IsCompactOverlay)
            return IsAlwaysOnTop;

        bool next = !_overlapped.IsAlwaysOnTop;
        _overlapped.IsAlwaysOnTop = next;
        return next;
    }

    public event Action<bool>? FullscreenChanged;
    public event Action<bool>? CompactOverlayChanged;
    public event Action<bool>? MaximizedChanged;

    public WindowChromeController(Window window)
    {
        _window = window;
        _overlapped = OverlappedPresenter.Create();
        _window.AppWindow.SetPresenter(_overlapped);

        // Permanently disable native system caption buttons so custom WinUI controls are the sole chrome.
        _window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        _taskbarButtonCreatedMsg = TaskbarNative.RegisterWindowMessage("TaskbarButtonCreated");

        InstallSubclass();
        RegisterPowerNotifications();
        CenterWindow();
        _window.AppWindow.Changed += OnAppWindowChanged;
    }

    public IntPtr Hwnd => _hwnd != IntPtr.Zero ? _hwnd : WindowNative.GetWindowHandle(_window);

    public void Minimize()
    {
        if (_disposed)
            return;

        if (IsFullscreen)
        {
            IntPtr hwnd = Hwnd;
            if (hwnd != IntPtr.Zero)
                _ = WindowNativeMethods.ShowWindow(hwnd, WindowNativeMethods.SwMinimize);
            return;
        }

        _overlapped.Minimize();
    }

    public void ToggleMaximize()
    {
        if (_disposed)
            return;

        if (IsFullscreen)
        {
            // Snapshot restored bounds before RestoreOverlapped() fires OnAppWindowChanged synchronously.
            bool hadBounds = _hasRestoredBounds;
            RectInt32 restoredBounds = _lastRestoredBounds;
            _wasMaximizedBeforeFullscreen = false;
            WithPresenterSwitch(() => RestoreOverlappedState(wasMaximized: false, hadBounds, restoredBounds, forceRestore: true));
            return;
        }

        if (_overlapped.State == OverlappedPresenterState.Maximized)
            _overlapped.Restore();
        else
            _overlapped.Maximize();
    }

    private double EffectiveBoxFraction => _manualBoxFraction ?? DefaultAutofitFraction;

    public void SetFitWindowToVideo(bool enabled)
    {
        if (_disposed || _fitWindowToVideo == enabled)
            return;

        _fitWindowToVideo = enabled;

        if (_fitWindowToVideo)
        {
            if (_videoAspectRatio > 0)
                ApplyVideoAspectFit();
        }
        else if (!IsFullscreen && !IsMaximized && !_hasCustomWindowSize)
        {
            ApplyFixedAutofit();
        }
    }

    public PixelSize? SetVideoSize(int displayWidth, int displayHeight)
    {
        if (_disposed || !AspectFitCalculator.TryComputeAspectRatio(displayWidth, displayHeight, out double ratio))
            return null;

        _videoAspectRatio = ratio;
        return _fitWindowToVideo ? ApplyVideoAspectFit() : null;
    }

    public void ClearVideoAspectRatio()
    {
        _videoAspectRatio = 0;
    }

    public void RestoreOverlapped()
    {
        if (_disposed)
            return;

        _window.AppWindow.SetPresenter(_overlapped);
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (_disposed || IsFullscreen == fullscreen)
            return;

        if (fullscreen)
        {
            if (IsCompactOverlay)
            {
                _wasMaximizedBeforeFullscreen = _wasMaximizedBeforeCompact;
            }
            else
            {
                _wasMaximizedBeforeFullscreen = IsMaximized;
                SnapshotRestoredBounds();
            }
            WithPresenterSwitch(() => _window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen));
        }
        else
        {
            bool hadBounds = _hasRestoredBounds;
            RectInt32 restoredBounds = _lastRestoredBounds;
            WithPresenterSwitch(() => RestoreOverlappedState(_wasMaximizedBeforeFullscreen, hadBounds, restoredBounds));
        }
    }

    public void ToggleFullscreen() => SetFullscreen(!IsFullscreen);

    public void SetCompactOverlay(bool compact)
    {
        if (_disposed || IsCompactOverlay == compact)
            return;

        if (compact)
        {
            if (IsFullscreen)
            {
                _wasMaximizedBeforeCompact = _wasMaximizedBeforeFullscreen;
            }
            else
            {
                _wasMaximizedBeforeCompact = IsMaximized;
                SnapshotRestoredBounds();
            }
            _hasCompactRestoreBounds = _hasRestoredBounds;
            _compactRestoreBounds = _lastRestoredBounds;

            var presenter = CompactOverlayPresenter.Create();
            presenter.InitialSize = CompactOverlaySize.Medium;
            WithPresenterSwitch(() =>
            {
                _window.AppWindow.SetPresenter(presenter);
                RectInt32 outerBounds = GetCurrentDisplayArea().OuterBounds;
                double monitorRatio = outerBounds.Height > 0 ? (double)outerBounds.Width / outerBounds.Height : 16.0 / 9.0;
                double scale = GetDpiScale();
                int targetW = (int)Math.Round(440.0 * scale);
                int targetH = Math.Max(1, (int)Math.Round(targetW / monitorRatio));
                _window.AppWindow.Resize(new SizeInt32(targetW, targetH));
            });
        }
        else
        {
            bool hadBounds = _hasCompactRestoreBounds || _hasRestoredBounds;
            RectInt32 restoredBounds = _hasCompactRestoreBounds ? _compactRestoreBounds : _lastRestoredBounds;
            _hasCompactRestoreBounds = false;
            WithPresenterSwitch(() => RestoreOverlappedState(_wasMaximizedBeforeCompact, hadBounds, restoredBounds));
        }
    }

    public void ToggleCompactOverlay() => SetCompactOverlay(!IsCompactOverlay);

    public RectInt32 GetRestoredBounds()
    {
        if (!_disposed && !IsFullscreen && !IsCompactOverlay && _overlapped.State == OverlappedPresenterState.Restored)
        {
            PointInt32 pos = _window.AppWindow.Position;
            SizeInt32 size = _window.AppWindow.Size;
            _lastRestoredBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
            _hasRestoredBounds = true;
        }

        if (_hasRestoredBounds)
            return _lastRestoredBounds;

        PointInt32 fallbackPos = _window.AppWindow.Position;
        SizeInt32 fallbackSize = _window.AppWindow.Size;
        return new RectInt32(fallbackPos.X, fallbackPos.Y, fallbackSize.Width, fallbackSize.Height);
    }

    public bool ApplySavedBounds(int? x, int? y, int? width, int? height, bool applySize)
    {
        if (_disposed || x is not int savedX || y is not int savedY)
            return false;

        SizeInt32 currentSize = _window.AppWindow.Size;
        int targetW = applySize && width is int sw && sw > 0 ? sw : currentSize.Width;
        int targetH = applySize && height is int sh && sh > 0 ? sh : currentSize.Height;

        DisplayArea area = DisplayArea.GetFromRect(
            new RectInt32(savedX, savedY, Math.Max(1, targetW), Math.Max(1, targetH)),
            DisplayAreaFallback.Nearest);
        RectInt32 work = area.WorkArea;

        var targetRect = new WinRect
        {
            Left = savedX,
            Top = savedY,
            Right = savedX + Math.Max(1, targetW),
            Bottom = savedY + Math.Max(1, targetH)
        };
        double currentScale = GetDpiScale();
        double targetScale = WindowNativeMethods.GetDpiScaleForRect(targetRect, currentScale);

        var (minW, minH) = GetMinimumOuterSizePx(work, targetScale);
        targetW = Math.Clamp(targetW, minW, Math.Max(minW, work.Width));
        targetH = Math.Clamp(targetH, minH, Math.Max(minH, work.Height));

        int maxX = work.X + Math.Max(0, work.Width - targetW);
        int maxY = work.Y + Math.Max(0, work.Height - targetH);
        int clampedX = Math.Clamp(savedX, work.X, maxX);
        int clampedY = Math.Clamp(savedY, work.Y, maxY);

        try
        {
            _hasUserMovedWindow = true;
            bool appliedSize = applySize && width is int w && w > 0 && height is int h && h > 0;
            if (appliedSize)
            {
                _hasCustomWindowSize = true;
                var (curFrameW, curFrameH) = GetFrameInsetsPx();
                double scaleRatio = currentScale > 0 ? targetScale / currentScale : 1.0;
                int frameW = (int)Math.Round(curFrameW * scaleRatio);
                int frameH = (int)Math.Round(curFrameH * scaleRatio);
                int clientW = Math.Max(1, targetW - frameW);
                int clientH = Math.Max(1, targetH - frameH);
                _manualBoxFraction = AspectFitCalculator.ComputeBoxFraction(
                    clientW, clientH, area.OuterBounds.Width, area.OuterBounds.Height);
            }
            _lastRestoredBounds = new RectInt32(clampedX, clampedY, targetW, targetH);
            _hasRestoredBounds = true;
            _window.AppWindow.MoveAndResize(_lastRestoredBounds);
            ScheduleCursorRefresh();
            return appliedSize;
        }
        catch (Exception ex)
        {
            AppLog.Warn(nameof(WindowChromeController), $"ApplySavedBounds failed: {ex.Message}", ex);
            return false;
        }
    }

    public void RestoreIfMinimized()
    {
        if (_disposed)
            return;

        IntPtr hwnd = Hwnd;
        if (hwnd != IntPtr.Zero && WindowNativeMethods.IsIconic(hwnd))
            _ = WindowNativeMethods.ShowWindow(hwnd, WindowNativeMethods.SwRestore);
        else if (_overlapped.State == OverlappedPresenterState.Minimized)
            _overlapped.Restore();
    }

    public void BringToForeground()
    {
        if (_disposed)
            return;

        RestoreIfMinimized();
        IntPtr hwnd = Hwnd;
        bool focused = WindowNativeMethods.SetForegroundWindow(hwnd);
        _window.Activate();

        if (!focused && !_overlapped.IsAlwaysOnTop && !IsFullscreen && !IsCompactOverlay)
        {
            _overlapped.IsAlwaysOnTop = true;
            _overlapped.IsAlwaysOnTop = false;
            _ = WindowNativeMethods.SetForegroundWindow(hwnd);
        }
    }

    public void UpdateMinimumSize()
    {
        if (_disposed || IsFullscreen || IsCompactOverlay)
            return;

        RectInt32 workArea = GetCurrentWorkArea();
        var (minW, minH) = GetMinimumOuterSizePx(workArea, GetDpiScale());

        if (_overlapped.PreferredMinimumWidth != minW)
            _overlapped.PreferredMinimumWidth = minW;

        if (_overlapped.PreferredMinimumHeight != minH)
            _overlapped.PreferredMinimumHeight = minH;

        if (_overlapped.State == OverlappedPresenterState.Restored)
        {
            SizeInt32 current = _window.AppWindow.Size;
            if (current.Width < minW || current.Height < minH)
                ApplyWindowSize(Math.Max(current.Width, minW), Math.Max(current.Height, minH), workArea);
        }
    }

    public void ApplyFixedAutofit()
    {
        if (_disposed)
            return;

        if (IsFullscreen || IsCompactOverlay)
            RestoreOverlapped();

        if (_overlapped.State != OverlappedPresenterState.Restored)
            _overlapped.Restore();

        if (_overlapped.State != OverlappedPresenterState.Restored)
            return;

        _hasCustomWindowSize = false;
        _manualBoxFraction = null;

        if (_fitWindowToVideo && _videoAspectRatio > 0)
        {
            ApplyVideoAspectFit();
            return;
        }

        DisplayArea displayArea = GetCurrentDisplayArea();
        RectInt32 workArea = displayArea.WorkArea;
        RectInt32 outerBounds = displayArea.OuterBounds;
        var (frameW, frameH) = GetFrameInsetsPx();
        var (minOuterW, minOuterH) = GetMinimumOuterSizePx(workArea, GetDpiScale());

        int maxClientW = Math.Max(1, workArea.Width - frameW);
        int maxClientH = Math.Max(1, workArea.Height - frameH);
        int minClientW = Math.Max(1, minOuterW - frameW);
        int minClientH = Math.Max(1, minOuterH - frameH);

        // Percentage applies to the full monitor bounds (not minus taskbar), preserving exact aspect ratio.
        int boxW = Math.Min(maxClientW, Math.Max(1, (int)Math.Round(outerBounds.Width * DefaultAutofitFraction)));
        int boxH = Math.Min(maxClientH, Math.Max(1, (int)Math.Round(outerBounds.Height * DefaultAutofitFraction)));
        double monitorRatio = outerBounds.Height > 0 ? (double)outerBounds.Width / outerBounds.Height : 16.0 / 9.0;
        PixelSize targetClient = AspectFitCalculator.FitInsideBox(monitorRatio, boxW, boxH, minClientW, minClientH);
        ApplyWindowSize(targetClient.Width + frameW, targetClient.Height + frameH, workArea);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopCursorSettleTimer();
        _window.AppWindow.Changed -= OnAppWindowChanged;
        UnregisterPowerNotifications();
        RemoveSubclass();
    }

    private PixelSize? ApplyVideoAspectFit()
    {
        if (_disposed || IsFullscreen || _overlapped.State != OverlappedPresenterState.Restored || _videoAspectRatio <= 0)
            return null;

        DisplayArea displayArea = GetCurrentDisplayArea();
        RectInt32 workArea = displayArea.WorkArea;
        RectInt32 outerBounds = displayArea.OuterBounds;
        var (frameW, frameH) = GetFrameInsetsPx();
        var (minOuterW, minOuterH) = GetMinimumOuterSizePx(workArea, GetDpiScale());

        int maxClientW = Math.Max(1, workArea.Width - frameW);
        int maxClientH = Math.Max(1, workArea.Height - frameH);
        int minClientW = Math.Max(1, minOuterW - frameW);
        int minClientH = Math.Max(1, minOuterH - frameH);

        SizeInt32 currentOuter = _window.AppWindow.Size;
        int currentClientW = Math.Max(1, currentOuter.Width - frameW);
        int currentClientH = Math.Max(1, currentOuter.Height - frameH);

        double referenceFraction = EffectiveBoxFraction;
        int boxW = Math.Min(maxClientW, Math.Max(1, (int)Math.Round(outerBounds.Width * referenceFraction)));
        int boxH = Math.Min(maxClientH, Math.Max(1, (int)Math.Round(outerBounds.Height * referenceFraction)));
        PixelSize targetClient = AspectFitCalculator.FitInsideBox(_videoAspectRatio, boxW, boxH, minClientW, minClientH);

        if (Math.Abs(targetClient.Width - currentClientW) <= 1 &&
            Math.Abs(targetClient.Height - currentClientH) <= 1)
        {
            return null;
        }

        ApplyWindowSize(targetClient.Width + frameW, targetClient.Height + frameH, workArea);
        return targetClient;
    }

    public double GetDpiScale()
    {
        IntPtr hwnd = Hwnd;
        if (hwnd != IntPtr.Zero)
        {
            uint dpi = WindowNativeMethods.GetDpiForWindow(hwnd);
            if (dpi > 0)
                return dpi / 96.0;
        }

        return _window.Content?.XamlRoot?.RasterizationScale is double rs && rs > 0 ? rs : 1.0;
    }

    private void SnapshotRestoredBounds()
    {
        if (_overlapped.State != OverlappedPresenterState.Restored)
            return;

        PointInt32 pos = _window.AppWindow.Position;
        SizeInt32 size = _window.AppWindow.Size;
        _lastRestoredBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
        _hasRestoredBounds = true;
    }

    private void RestoreOverlappedState(bool wasMaximized, bool hadBounds, RectInt32 restoredBounds, bool forceRestore = false)
    {
        RestoreOverlapped();
        if (forceRestore)
            _overlapped.Restore();

        if (wasMaximized)
        {
            _overlapped.Maximize();
        }
        else if (hadBounds)
        {
            _window.AppWindow.MoveAndResize(restoredBounds);
            if (_fitWindowToVideo && _videoAspectRatio > 0)
                ApplyVideoAspectFit();
        }
        else if (_fitWindowToVideo && _videoAspectRatio > 0)
        {
            ApplyVideoAspectFit();
        }
        else
        {
            ApplyFixedAutofit();
        }
    }

    private void WithPresenterSwitch(Action action)
    {
        _isSwitchingPresenter = true;
        try
        {
            WithTransitionsDisabled(action);
        }
        finally
        {
            _isSwitchingPresenter = false;
        }

        if (!IsFullscreen && !IsCompactOverlay)
            UpdateMinimumSize();
    }

    private void WithTransitionsDisabled(Action action)
    {
        IntPtr hwnd = Hwnd;
        if (hwnd == IntPtr.Zero)
        {
            action();
            return;
        }

        int disable = 1;
        _ = WindowNativeMethods.DwmSetWindowAttribute(hwnd, WindowNativeMethods.DwmwaTransitionsForceDisabled, ref disable, sizeof(int));
        try
        {
            action();
        }
        finally
        {
            int enable = 0;
            _ = WindowNativeMethods.DwmSetWindowAttribute(hwnd, WindowNativeMethods.DwmwaTransitionsForceDisabled, ref enable, sizeof(int));
        }
    }

    private DisplayArea GetCurrentDisplayArea() =>
        DisplayArea.GetFromWindowId(_window.AppWindow.Id, DisplayAreaFallback.Nearest);

    private RectInt32 GetCurrentWorkArea() => GetCurrentDisplayArea().WorkArea;

    private (int FrameWidthPx, int FrameHeightPx) GetFrameInsetsPx()
    {
        IntPtr hwnd = Hwnd;
        if (hwnd != IntPtr.Zero &&
            WindowNativeMethods.GetWindowRect(hwnd, out WinRect outer) &&
            WindowNativeMethods.GetClientRect(hwnd, out WinRect client))
        {
            int frameW = Math.Max(0, (outer.Right - outer.Left) - (client.Right - client.Left));
            int frameH = Math.Max(0, (outer.Bottom - outer.Top) - (client.Bottom - client.Top));
            return (frameW, frameH);
        }

        return (0, 0);
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_disposed)
            return;

        if (args.DidPresenterChange)
        {
            FullscreenChanged?.Invoke(IsFullscreen);
            CompactOverlayChanged?.Invoke(IsCompactOverlay);
        }

        bool isMaximized = IsMaximized;
        bool maximizeStateChanged = isMaximized != _lastIsMaximized;
        _lastIsMaximized = isMaximized;

        if (args.DidSizeChange || args.DidPresenterChange)
            MaximizedChanged?.Invoke(isMaximized);

        if (args.DidPresenterChange || maximizeStateChanged)
            ScheduleCursorRefresh(includeSettle: true);

        if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
        {
            if (!_isSwitchingPresenter && !IsFullscreen && !IsCompactOverlay && _overlapped.State == OverlappedPresenterState.Restored)
            {
                PointInt32 pos = _window.AppWindow.Position;
                SizeInt32 size = _window.AppWindow.Size;
                _lastRestoredBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
                _hasRestoredBounds = true;
            }

            if (!_isSwitchingPresenter)
                UpdateMinimumSize();
        }
    }

    private (int MinWidthPx, int MinHeightPx) GetMinimumOuterSizePx(RectInt32 workArea, double scale)
    {
        int maxAllowedW = Math.Max(1, (int)Math.Round(workArea.Width * DefaultAutofitFraction));
        int maxAllowedH = Math.Max(1, (int)Math.Round(workArea.Height * DefaultAutofitFraction));

        int minW = Math.Clamp((int)Math.Round(MinWindowWidthDip * scale), 1, maxAllowedW);
        int minH = Math.Clamp((int)Math.Round(MinWindowHeightDip * scale), 1, maxAllowedH);
        return (minW, minH);
    }

    private void CenterWindow()
    {
        if (_disposed || IsFullscreen || IsCompactOverlay || _overlapped.State != OverlappedPresenterState.Restored)
            return;

        RectInt32 workArea = GetCurrentWorkArea();
        SizeInt32 size = _window.AppWindow.Size;
        int x = workArea.X + Math.Max(0, (workArea.Width - size.Width) / 2);
        int y = workArea.Y + Math.Max(0, (workArea.Height - size.Height) / 2);
        _window.AppWindow.Move(new PointInt32(x, y));
    }

    private void ApplyWindowSize(int targetOuterW, int targetOuterH, RectInt32 workArea)
    {
        if (_disposed || IsFullscreen || IsCompactOverlay || _overlapped.State != OverlappedPresenterState.Restored)
            return;

        int x;
        int y;
        if (!_hasUserMovedWindow)
        {
            x = workArea.X + Math.Max(0, (workArea.Width - targetOuterW) / 2);
            y = workArea.Y + Math.Max(0, (workArea.Height - targetOuterH) / 2);
        }
        else
        {
            PointInt32 currentPos = _window.AppWindow.Position;
            SizeInt32 currentSize = _window.AppWindow.Size;
            int centerX = currentPos.X + (currentSize.Width / 2);
            int centerY = currentPos.Y + (currentSize.Height / 2);

            int maxX = workArea.X + Math.Max(0, workArea.Width - targetOuterW);
            int maxY = workArea.Y + Math.Max(0, workArea.Height - targetOuterH);

            x = Math.Clamp(centerX - (targetOuterW / 2), workArea.X, maxX);
            y = Math.Clamp(centerY - (targetOuterH / 2), workArea.Y, maxY);
        }

        try
        {
            _window.AppWindow.MoveAndResize(new RectInt32(x, y, targetOuterW, targetOuterH));
            ScheduleCursorRefresh();
        }
        catch (Exception ex)
        {
            AppLog.Warn(nameof(WindowChromeController), $"MoveAndResize failed: {ex.Message}", ex);
        }
    }

    /// <summary>Coalesces a Win32 hit-test/WM_SETCURSOR refresh after bounds or presenter transitions settle.</summary>
    public void ScheduleCursorRefresh(bool includeSettle = false)
    {
        if (_disposed)
            return;

        Microsoft.UI.Dispatching.DispatcherQueue? dispatcher = _window.DispatcherQueue;
        if (dispatcher is null)
            return;

        if (!_cursorRefreshQueued)
        {
            _cursorRefreshQueued = true;
            bool enqueued = dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _cursorRefreshQueued = false;
                if (!_disposed)
                    _ = WindowNativeMethods.RefreshCursorAtPointer(Hwnd);
            });
            if (!enqueued)
                _cursorRefreshQueued = false;
        }

        if (includeSettle)
        {
            _cursorSettleTimer ??= CreateCursorSettleTimer();
            _cursorSettleTimer.Stop();
            _cursorSettleTimer.Start();
        }
    }

    private DispatcherTimer CreateCursorSettleTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(CursorSettleDelayMs) };
        timer.Tick += OnCursorSettleTick;
        return timer;
    }

    private void OnCursorSettleTick(object? sender, object e)
    {
        _cursorSettleTimer?.Stop();
        if (_disposed)
            return;

        _ = WindowNativeMethods.RefreshCursorAtPointer(Hwnd);
    }

    private void StopCursorSettleTimer()
    {
        if (_cursorSettleTimer is null)
            return;

        _cursorSettleTimer.Stop();
        _cursorSettleTimer.Tick -= OnCursorSettleTick;
        _cursorSettleTimer = null;
    }

    private void LockSizingRect(nuint edge, ref WinRect rect)
    {
        double ratio = _videoAspectRatio;
        if (!_fitWindowToVideo || ratio <= 0 || IsFullscreen || IsCompactOverlay || _overlapped.State != OverlappedPresenterState.Restored)
            return;

        var (frameW, frameH) = GetFrameInsetsPx();
        int clientW = Math.Max(1, (rect.Right - rect.Left) - frameW);
        int clientH = Math.Max(1, (rect.Bottom - rect.Top) - frameH);

        int newClientW = clientW;
        int newClientH = clientH;

        bool adjustWidthFromHeight = edge is WindowNativeMethods.WmszTop or WindowNativeMethods.WmszBottom;
        bool adjustHeightFromWidth = edge is WindowNativeMethods.WmszLeft or WindowNativeMethods.WmszRight;

        if (adjustWidthFromHeight)
        {
            newClientW = Math.Max(1, (int)Math.Round(clientH * ratio));
        }
        else if (adjustHeightFromWidth)
        {
            newClientH = Math.Max(1, (int)Math.Round(clientW / ratio));
        }
        else
        {
            // Corner drag: follow whichever axis moved further relative to the video ratio.
            int candidateH = Math.Max(1, (int)Math.Round(clientW / ratio));
            if (Math.Abs(candidateH - clientH) <= Math.Abs((int)Math.Round(clientH * ratio) - clientW))
                newClientH = candidateH;
            else
                newClientW = Math.Max(1, (int)Math.Round(clientH * ratio));
        }

        RectInt32 work = GetCurrentWorkArea();
        var (minOuterW, minOuterH) = GetMinimumOuterSizePx(work, GetDpiScale());
        int minClientW = Math.Max(1, minOuterW - frameW);
        int minClientH = Math.Max(1, minOuterH - frameH);
        int maxClientW = Math.Max(minClientW, work.Width - frameW);
        int maxClientH = Math.Max(minClientH, work.Height - frameH);

        int clampedW = Math.Clamp(newClientW, minClientW, maxClientW);
        int clampedH = Math.Clamp(newClientH, minClientH, maxClientH);
        if (clampedW != newClientW || clampedH != newClientH)
        {
            // Project the free axis directly from the exact ratio when pinned to a bound to avoid rounding jitter.
            double scaleW = newClientW > 0 ? (double)clampedW / newClientW : 1.0;
            double scaleH = newClientH > 0 ? (double)clampedH / newClientH : 1.0;
            bool isExpandingClamp = scaleW > 1.0 || scaleH > 1.0;
            bool pinWidth = isExpandingClamp ? scaleW >= scaleH : scaleW <= scaleH;
            if (pinWidth)
            {
                newClientW = clampedW;
                newClientH = Math.Clamp((int)Math.Round(newClientW / ratio), minClientH, maxClientH);
            }
            else
            {
                newClientH = clampedH;
                newClientW = Math.Clamp((int)Math.Round(newClientH * ratio), minClientW, maxClientW);
            }
        }

        int newOuterW = newClientW + frameW;
        int newOuterH = newClientH + frameH;

        if (edge is WindowNativeMethods.WmszLeft or WindowNativeMethods.WmszTopLeft or WindowNativeMethods.WmszBottomLeft)
            rect.Left = rect.Right - newOuterW;
        else
            rect.Right = rect.Left + newOuterW;

        if (edge is WindowNativeMethods.WmszTop or WindowNativeMethods.WmszTopLeft or WindowNativeMethods.WmszTopRight)
            rect.Top = rect.Bottom - newOuterH;
        else
            rect.Bottom = rect.Top + newOuterH;
    }

    private void RecordManualSize(WinRect outerRect)
    {
        if (_disposed || IsFullscreen || IsCompactOverlay || _overlapped.State != OverlappedPresenterState.Restored)
            return;

        RectInt32 outerBounds = GetCurrentDisplayArea().OuterBounds;
        var (frameW, frameH) = GetFrameInsetsPx();
        int clientW = Math.Max(1, (outerRect.Right - outerRect.Left) - frameW);
        int clientH = Math.Max(1, (outerRect.Bottom - outerRect.Top) - frameH);

        _hasCustomWindowSize = true;
        _manualBoxFraction = AspectFitCalculator.ComputeBoxFraction(
            clientW, clientH, outerBounds.Width, outerBounds.Height);
    }

    private unsafe void InstallSubclass()
    {
        if (_hwnd != IntPtr.Zero)
            return;

        _hwnd = WindowNative.GetWindowHandle(_window);
        if (_hwnd == IntPtr.Zero)
            return;

        GCHandle handle = GCHandle.Alloc(this, GCHandleType.Normal);
        IntPtr handlePtr = GCHandle.ToIntPtr(handle);
        delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;

        if (WindowNativeMethods.SetWindowSubclass(_hwnd, proc, SubclassId, (nuint)handlePtr))
        {
            _gcHandlePtr = handlePtr;
        }
        else
        {
            handle.Free();
            AppLog.Warn(nameof(WindowChromeController), "SetWindowSubclass failed; drag/aspect locking disabled.");
        }
    }

    private void RegisterPowerNotifications()
    {
        if (_hwnd == IntPtr.Zero || _powerNotifyHandle != IntPtr.Zero)
            return;

        _powerNotifyHandle = PowerNative.RegisterSuspendResumeNotification(_hwnd, PowerNative.DeviceNotifyWindowHandle);
        if (_powerNotifyHandle == IntPtr.Zero)
            AppLog.Warn(nameof(WindowChromeController), "RegisterSuspendResumeNotification failed; auto-pause on sleep disabled.");

        if (!_sessionNotifyRegistered)
        {
            _sessionNotifyRegistered = PowerNative.WTSRegisterSessionNotification(_hwnd, PowerNative.NotifyForThisSession);
            if (!_sessionNotifyRegistered)
                AppLog.Warn(nameof(WindowChromeController), "WTSRegisterSessionNotification failed; auto-pause on lock disabled.");
        }
    }

    private void UnregisterPowerNotifications()
    {
        IntPtr handle = Interlocked.Exchange(ref _powerNotifyHandle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
            _ = PowerNative.UnregisterSuspendResumeNotification(handle);

        if (_sessionNotifyRegistered && _hwnd != IntPtr.Zero)
        {
            _sessionNotifyRegistered = false;
            _ = PowerNative.WTSUnRegisterSessionNotification(_hwnd);
        }
    }

    private unsafe void RemoveSubclass()
    {
        IntPtr hwnd = _hwnd;
        IntPtr handlePtr = Interlocked.Exchange(ref _gcHandlePtr, IntPtr.Zero);
        if (handlePtr == IntPtr.Zero)
            return;

        if (hwnd != IntPtr.Zero)
        {
            delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
            _ = WindowNativeMethods.RemoveWindowSubclass(hwnd, proc, SubclassId);
        }

        GCHandle.FromIntPtr(handlePtr).Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe nint SubclassProc(
        IntPtr hwnd,
        uint msg,
        nuint wParam,
        nint lParam,
        nuint subclassId,
        nuint refData)
    {
        try
        {
            if (refData != 0)
            {
                var handle = GCHandle.FromIntPtr((IntPtr)refData);
                if (handle.IsAllocated && handle.Target is WindowChromeController controller)
                {
                    if (controller._taskbarButtonCreatedMsg != 0 && msg == controller._taskbarButtonCreatedMsg)
                    {
                        controller.TaskbarButtonCreated?.Invoke();
                        return 0;
                    }

                    if (msg == TaskbarNative.WmCommand && ((wParam >> 16) & 0xFFFF) == TaskbarNative.ThbnClicked)
                    {
                        controller.TaskbarButtonClicked?.Invoke((uint)(wParam & 0xFFFF));
                        return 0;
                    }

                    if (msg == RawInputNative.WmInput && lParam != 0)
                        controller.RawInputHandler?.Invoke(lParam);

                    if ((msg == WindowNativeMethods.WmNcRButtonDown || msg == WindowNativeMethods.WmNcRButtonUp) &&
                        wParam == WindowNativeMethods.HtCaption)
                    {
                        return 0;
                    }

                    if (msg == WindowNativeMethods.WmExitSizeMove)
                        controller.ScheduleCursorRefresh(includeSettle: true);

                    if (msg == WindowNativeMethods.WmSizing && lParam != 0)
                    {
                        ref WinRect sizingRect = ref *(WinRect*)lParam;
                        controller.LockSizingRect(wParam, ref sizingRect);
                        controller.RecordManualSize(sizingRect);
                        return 1;
                    }

                    if (msg == WindowNativeMethods.WmMoving && lParam != 0)
                    {
                        WinRect next = *(WinRect*)lParam;
                        if (WindowNativeMethods.GetWindowRect(hwnd, out WinRect current) &&
                            (next.Left != current.Left || next.Top != current.Top))
                        {
                            controller._hasUserMovedWindow = true;
                        }
                    }

                    if ((msg == PowerNative.WmPowerBroadcast && wParam == PowerNative.PbtApmSuspend) ||
                        (msg == PowerNative.WmWtsSessionChange && wParam == PowerNative.WtsSessionLock))
                    {
                        controller.SystemSuspending?.Invoke();
                        return msg == PowerNative.WmPowerBroadcast ? 1 : 0;
                    }

                    if (msg == WindowNativeMethods.WmNcDestroy)
                    {
                        nint result = WindowNativeMethods.DefSubclassProc(hwnd, msg, wParam, lParam);
                        controller.UnregisterPowerNotifications();
                        controller.RemoveSubclass();
                        return result;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(WindowChromeController), $"Window subclass proc failed for msg 0x{msg:X}", ex);
        }

        return WindowNativeMethods.DefSubclassProc(hwnd, msg, wParam, lParam);
    }
}
