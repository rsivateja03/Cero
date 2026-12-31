using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Native.Mpv;

namespace Cero.App.Engine;

/// <summary>Lazy second libmpv instance rendering keyframe-only hover/drag previews straight to a small SwapChainPanel.</summary>
public sealed class SeekThumbnailEngine : IDisposable
{
    private const double MinSeekDeltaSeconds = 0.2;
    private const long InFlightStaleMs = 90;
    private const int MinPhysicalPx = 36;
    private const int MaxPhysicalPx = 640;

    private readonly DispatcherQueue _dispatcher;
    private readonly SwapChainPanel _panel;
    private readonly Lock _gate = new();

    private IntPtr _ctxHandle;
    private Thread? _eventThread;
    private IntPtr _currentSwapChainPtr;
    private IntPtr _pendingSwapChainPtr;

    private string? _loadedPath;
    private ulong _nextCommandId = 1;
    private ulong _latestLoadCommandId;
    private bool _loadCommandAccepted;
    private bool _activeFileReady;
    private int _lastWidthPx;
    private int _lastHeightPx;
    private bool _fileLoaded;
    private bool _hasPresentedFrame;
    private bool _inFlightSeek;
    private long _inFlightStartedTickMs;
    private double _lastDispatchedSeekSeconds = -1.0;
    private double? _pendingSeekSeconds;
    private bool _isPanelLoaded;
    private int _shuttingDownFlag;
    private int _forceExitEventLoopFlag;
    private int _disposedFlag;

    public SeekThumbnailEngine(DispatcherQueue dispatcher, SwapChainPanel panel)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _isPanelLoaded = _panel.IsLoaded;

        _panel.Loaded += OnPanelLoaded;
        _panel.SizeChanged += OnPanelSizeChanged;
        _panel.CompositionScaleChanged += OnPanelCompositionScaleChanged;
    }

    public void EnsureLoaded(string filePath, double targetSeconds, int physicalWidthPx, int physicalHeightPx)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || string.IsNullOrWhiteSpace(filePath))
            return;

        (int safeW, int safeH) = ResolvePhysicalSize(physicalWidthPx, physicalHeightPx);

        EnsureInitialized(safeW, safeH);
        if (GetLiveContext() == IntPtr.Zero)
            return;

        if (_lastWidthPx != safeW || _lastHeightPx != safeH)
        {
            _lastWidthPx = safeW;
            _lastHeightPx = safeH;
            SetPropertyString("d3d11-composition-size", $"{safeW}x{safeH}");
            ApplyScale();
        }

        bool isNewFile;
        ulong commandId = 0;
        double safeTarget = double.IsFinite(targetSeconds) && targetSeconds > 0 ? targetSeconds : 0.0;
        lock (_gate)
        {
            isNewFile = !string.Equals(_loadedPath, filePath, StringComparison.OrdinalIgnoreCase);
            if (isNewFile)
            {
                commandId = _nextCommandId++;
                _latestLoadCommandId = commandId;
                _loadCommandAccepted = false;
                _activeFileReady = false;
                _loadedPath = filePath;
                _fileLoaded = false;
                _hasPresentedFrame = false;
                _inFlightSeek = true;
                _inFlightStartedTickMs = Environment.TickCount64;
                _lastDispatchedSeekSeconds = safeTarget;
                _pendingSeekSeconds = null;
            }
        }

        if (isNewFile)
        {
            SetPanelOpacity(0.0, commandId);
            bool sent = safeTarget > 0.0
                ? CommandAsyncWithReply(
                    commandId,
                    "loadfile",
                    filePath,
                    "replace",
                    "-1",
                    $"start={safeTarget.ToString(CultureInfo.InvariantCulture)}")
                : CommandAsyncWithReply(commandId, "loadfile", filePath, "replace");

            if (!sent)
            {
                lock (_gate)
                {
                    if (_latestLoadCommandId == commandId)
                    {
                        _loadedPath = null;
                        _inFlightSeek = false;
                    }
                }
            }
        }
    }

    public void RequestSeek(double targetSeconds)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || !double.IsFinite(targetSeconds))
            return;

        double clamped = Math.Max(0.0, targetSeconds);
        bool sendNow = false;

        lock (_gate)
        {
            if (string.IsNullOrEmpty(_loadedPath))
                return;

            if (!_fileLoaded)
            {
                _pendingSeekSeconds = clamped;
                return;
            }

            if (Math.Abs(clamped - _lastDispatchedSeekSeconds) < MinSeekDeltaSeconds &&
                !_pendingSeekSeconds.HasValue)
            {
                return;
            }

            long nowMs = Environment.TickCount64;
            if (_inFlightSeek && (nowMs - _inFlightStartedTickMs) < InFlightStaleMs)
            {
                _pendingSeekSeconds = clamped;
                return;
            }

            _inFlightSeek = true;
            _inFlightStartedTickMs = nowMs;
            _lastDispatchedSeekSeconds = clamped;
            _pendingSeekSeconds = null;
            sendNow = true;
        }

        if (sendNow)
            CommandAsync("seek", clamped.ToString(CultureInfo.InvariantCulture), "absolute+keyframes");
    }

    public void ClearMedia()
    {
        ulong commandId;
        lock (_gate)
        {
            commandId = _nextCommandId++;
            _latestLoadCommandId = commandId;
            _loadCommandAccepted = false;
            _activeFileReady = false;
            _loadedPath = null;
            _fileLoaded = false;
            _hasPresentedFrame = false;
            _inFlightSeek = false;
            _pendingSeekSeconds = null;
            _lastDispatchedSeekSeconds = -1.0;
        }

        SetPanelOpacity(0.0, commandId);
        if (GetLiveContext() != IntPtr.Zero)
            _ = CommandAsyncWithReply(commandId, "stop");
    }

    private void EnsureInitialized(int physicalWidthPx, int physicalHeightPx)
    {
        lock (_gate)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || Volatile.Read(ref _ctxHandle) != IntPtr.Zero)
                return;

            IntPtr ctx = MpvNative.mpv_create();
            if (ctx == IntPtr.Zero)
            {
                AppLog.Warn(nameof(SeekThumbnailEngine), "mpv_create() returned null for seek preview engine.");
                return;
            }

            try
            {
                SetOption(ctx, "config", "no");
                SetOption(ctx, "load-scripts", "no");
                SetOption(ctx, "osc", "no");
                SetOption(ctx, "input-default-bindings", "no");
                SetOption(ctx, "osd-level", "0");
                SetOption(ctx, "save-position-on-quit", "no");
                SetOption(ctx, "ytdl", "no");
                SetOption(ctx, "terminal", "no");

                SetOption(ctx, "aid", "no");
                SetOption(ctx, "sid", "no");
                SetOption(ctx, "sub-auto", "no");
                SetOption(ctx, "audio-file-auto", "no");
                SetOption(ctx, "cover-art-auto", "no");
                SetOption(ctx, "mute", "yes");
                SetOption(ctx, "idle", "yes");
                SetOption(ctx, "force-window", "yes");
                SetOption(ctx, "pause", "yes");
                SetOption(ctx, "keep-open", "yes");

                SetOption(ctx, "vo", "gpu");
                SetOption(ctx, "gpu-context", "d3d11");
                SetOption(ctx, "d3d11-output-mode", "composition");
                SetOption(ctx, "d3d11-composition-size", $"{physicalWidthPx}x{physicalHeightPx}");
                // Skip VSync wait and renderer latency buffering on the throwaway preview swap chain.
                SetOption(ctx, "d3d11-sync-interval", "0");
                SetOption(ctx, "swapchain-depth", "2");
                SetOption(ctx, "video-latency-hacks", "yes");
                try
                {
                    Directory.CreateDirectory(AppPaths.ShaderCacheDirectory);
                    SetOption(ctx, "gpu-shader-cache", "yes");
                    SetOption(ctx, "gpu-shader-cache-dir", AppPaths.ShaderCacheDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Debug(nameof(SeekThumbnailEngine), "Shader cache directory unavailable for preview engine", ex);
                }

                // Minimal GPU pipeline for tiny preview frames (no high-quality scalers, peak calc, or dithering).
                SetOption(ctx, "scale", "bilinear");
                SetOption(ctx, "dscale", "bilinear");
                SetOption(ctx, "cscale", "bilinear");
                SetOption(ctx, "dither-depth", "no");
                SetOption(ctx, "hdr-compute-peak", "no");
                SetOption(ctx, "tone-mapping", "auto");
                SetOption(ctx, "deband", "no");
                SetOption(ctx, "correct-downscaling", "no");
                SetOption(ctx, "linear-downscaling", "no");
                SetOption(ctx, "sigmoid-upscaling", "no");

                // Software decode the tiny keyframe preview so a second concurrent D3D11VA context
                // cannot contend with main playback's hardware decoder (e.g. AMD VCN 10-bit AV1 green frames).
                // Omit vd-lavc-skipframe=nonkey: on some 10-bit AV1 encodes libdav1d discards every frame to EOF.
                SetOption(ctx, "hwdec", "no");
                SetOption(ctx, "vd-lavc-threads", "2");
                SetOption(ctx, "vd-lavc-fast", "yes");
                SetOption(ctx, "vd-lavc-skiploopfilter", "all");

                SetOption(ctx, "hr-seek", "no");
                SetOption(ctx, "hr-seek-framedrop", "yes");
                SetOption(ctx, "cache", "no");
                SetOption(ctx, "demuxer-readahead-secs", "0");
                SetOption(ctx, "demuxer-max-bytes", "2097152");
                SetOption(ctx, "demuxer-max-back-bytes", "0");

                int initError = MpvNative.mpv_initialize(ctx);
                if (initError < 0)
                {
                    AppLog.Warn(nameof(SeekThumbnailEngine), $"Preview mpv_initialize failed ({FormatError(initError)}).");
                    MpvNative.mpv_terminate_destroy(ctx);
                    return;
                }

#if DEBUG
                RequestLogMessages(ctx, "warn");
#else
                RequestLogMessages(ctx, "error");
#endif
                Observe(ctx, "display-swapchain", 1, MpvFormat.Int64);

                _lastWidthPx = physicalWidthPx;
                _lastHeightPx = physicalHeightPx;
                IntPtr initialSwapChainPtr = IntPtr.Zero;
                if (TryGetInt64(ctx, "display-swapchain", out long initialSwapChain) && initialSwapChain != 0)
                {
                    initialSwapChainPtr = (IntPtr)initialSwapChain;
                    Marshal.AddRef(initialSwapChainPtr);
                }

                Volatile.Write(ref _ctxHandle, ctx);

                if (initialSwapChainPtr != IntPtr.Zero)
                    HandleSwapChainChanged(initialSwapChainPtr);

                _eventThread = new Thread(EventLoop)
                {
                    Name = "Cero-mpv-preview",
                    IsBackground = true
                };
                try
                {
                    _eventThread.Start();
                }
                catch
                {
                    if (initialSwapChainPtr != IntPtr.Zero)
                        HandleSwapChainChanged(IntPtr.Zero);
                    throw;
                }

                if (initialSwapChainPtr != IntPtr.Zero)
                    Marshal.Release(initialSwapChainPtr);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _ctxHandle, IntPtr.Zero);
                MpvNative.mpv_terminate_destroy(ctx);
                AppLog.Warn(nameof(SeekThumbnailEngine), "Failed to initialize seek preview engine", ex);
            }
        }
    }

    private unsafe void EventLoop()
    {
        while (Volatile.Read(ref _ctxHandle) != IntPtr.Zero)
        {
            IntPtr ctx = Volatile.Read(ref _ctxHandle);
            if (ctx == IntPtr.Zero)
                break;

            try
            {
                if (Volatile.Read(ref _forceExitEventLoopFlag) != 0)
                    break;

                IntPtr evPtr = MpvNative.mpv_wait_event(ctx, -1);
                if (Volatile.Read(ref _forceExitEventLoopFlag) != 0)
                    break;

                if (evPtr == IntPtr.Zero)
                    continue;

                MpvEvent ev = *(MpvEvent*)evPtr;
                if (ev.EventId == MpvEventId.Shutdown)
                {
                    break;
                }

                if (Volatile.Read(ref _shuttingDownFlag) != 0)
                    continue;

                HandleEvent(ev);
            }
            catch (Exception ex)
            {
                AppLog.Error(nameof(SeekThumbnailEngine), "Unhandled exception in preview mpv event loop", ex);
            }
        }
    }

    private unsafe void HandleEvent(MpvEvent ev)
    {
        switch (ev.EventId)
        {
            case MpvEventId.CommandReply:
                lock (_gate)
                {
                    if (ev.ReplyUserdata != 0 && ev.ReplyUserdata == _latestLoadCommandId && ev.Error >= 0 && !string.IsNullOrEmpty(_loadedPath))
                        _loadCommandAccepted = true;
                }
                break;

            case MpvEventId.StartFile:
                lock (_gate)
                {
                    if (_loadCommandAccepted && !string.IsNullOrEmpty(_loadedPath))
                        _activeFileReady = true;
                }
                break;

            case MpvEventId.QueueOverflow:
                lock (_gate)
                {
                    if (!string.IsNullOrEmpty(_loadedPath))
                    {
                        _loadCommandAccepted = true;
                        _activeFileReady = true;
                    }
                }
                break;

            case MpvEventId.FileLoaded:
                OnFileLoaded();
                break;

            case MpvEventId.PlaybackRestart:
                OnPlaybackRestart();
                break;

            case MpvEventId.PropertyChange when ev.ReplyUserdata == 1 && ev.Data != IntPtr.Zero:
                MpvEventProperty prop = *(MpvEventProperty*)ev.Data;
                if (prop.Format is MpvFormat.Int64 or MpvFormat.None)
                {
                    IntPtr ptr = prop.Format == MpvFormat.Int64 && prop.Data != IntPtr.Zero
                        ? (IntPtr)(*(long*)prop.Data)
                        : IntPtr.Zero;
                    HandleSwapChainChanged(ptr);
                }
                break;

            case MpvEventId.LogMessage when ev.Data != IntPtr.Zero:
                HandleLogMessage(*(MpvEventLogMessage*)ev.Data);
                break;
        }
    }

    private void OnFileLoaded()
    {
        double? pending;
        lock (_gate)
        {
            if (string.IsNullOrEmpty(_loadedPath) || !_loadCommandAccepted || !_activeFileReady)
                return;

            _fileLoaded = true;
            pending = _pendingSeekSeconds;
            _pendingSeekSeconds = null;
            if (pending is double p && Math.Abs(p - _lastDispatchedSeekSeconds) < MinSeekDeltaSeconds)
            {
                pending = null;
            }
            else if (pending is double next)
            {
                _inFlightSeek = true;
                _inFlightStartedTickMs = Environment.TickCount64;
                _lastDispatchedSeekSeconds = next;
            }
        }

        if (pending is double target)
            CommandAsync("seek", target.ToString(CultureInfo.InvariantCulture), "absolute+keyframes");
    }

    private void OnPlaybackRestart()
    {
        bool revealFrame = false;
        ulong revealLoadId = 0;
        double? nextSeek;
        long elapsedMs;

        lock (_gate)
        {
            if (string.IsNullOrEmpty(_loadedPath) || !_fileLoaded || !_loadCommandAccepted || !_activeFileReady)
                return;

            elapsedMs = Environment.TickCount64 - _inFlightStartedTickMs;
            if (!_hasPresentedFrame)
            {
                _hasPresentedFrame = true;
                revealFrame = true;
                revealLoadId = _latestLoadCommandId;
            }

            nextSeek = _pendingSeekSeconds;
            _pendingSeekSeconds = null;

            if (nextSeek is double next && Math.Abs(next - _lastDispatchedSeekSeconds) >= MinSeekDeltaSeconds)
            {
                _inFlightSeek = true;
                _inFlightStartedTickMs = Environment.TickCount64;
                _lastDispatchedSeekSeconds = next;
            }
            else
            {
                nextSeek = null;
                _inFlightSeek = false;
            }
        }

#if DEBUG
        AppLog.Debug(LogLayer.Mpv, nameof(SeekThumbnailEngine), $"Preview frame ready in {elapsedMs} ms");
#else
        _ = elapsedMs;
#endif
        if (revealFrame)
            SetPanelOpacity(1.0, revealLoadId);

        if (nextSeek is double target)
            CommandAsync("seek", target.ToString(CultureInfo.InvariantCulture), "absolute+keyframes");
    }

    private void HandleSwapChainChanged(IntPtr swapChainPtr)
    {
        // Retain a COM ref on the mpv event thread before crossing to UI thread (same guard as MainWindow).
        if (swapChainPtr != IntPtr.Zero)
            Marshal.AddRef(swapChainPtr);

        bool enqueued = _dispatcher.TryEnqueue(() =>
        {
            try
            {
                if (Volatile.Read(ref _disposedFlag) != 0 || swapChainPtr == _currentSwapChainPtr)
                    return;

                if (!_isPanelLoaded)
                {
                    if (swapChainPtr != _pendingSwapChainPtr)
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

    private void OnPanelLoaded(object sender, RoutedEventArgs e)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
            return;

        _isPanelLoaded = true;
        if (_pendingSwapChainPtr != IntPtr.Zero)
        {
            IntPtr pendingPtr = _pendingSwapChainPtr;
            _pendingSwapChainPtr = IntPtr.Zero;
            AttachSwapChain(pendingPtr);
            Marshal.Release(pendingPtr);
        }
    }

    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e) =>
        SyncCompositionSizeToPanel();

    private void OnPanelCompositionScaleChanged(SwapChainPanel sender, object args) =>
        SyncCompositionSizeToPanel();

    private void SyncCompositionSizeToPanel()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || GetLiveContext() == IntPtr.Zero)
            return;

        if (_panel.ActualWidth > 0 && _panel.ActualHeight > 0)
        {
            (int safeW, int safeH) = ResolvePhysicalSize(_lastWidthPx, _lastHeightPx);
            if (safeW != _lastWidthPx || safeH != _lastHeightPx)
            {
                _lastWidthPx = safeW;
                _lastHeightPx = safeH;
                SetPropertyString("d3d11-composition-size", $"{safeW}x{safeH}");
            }
        }

        ApplyScale();
    }

    private (int WidthPx, int HeightPx) ResolvePhysicalSize(int fallbackWidthPx, int fallbackHeightPx)
    {
        if (_panel.ActualWidth > 0 && _panel.ActualHeight > 0)
        {
            double scaleX = _panel.CompositionScaleX > 0 ? _panel.CompositionScaleX : 1.0;
            double scaleY = _panel.CompositionScaleY > 0 ? _panel.CompositionScaleY : 1.0;
            return (
                Math.Clamp((int)Math.Ceiling(_panel.ActualWidth * scaleX), MinPhysicalPx, MaxPhysicalPx),
                Math.Clamp((int)Math.Ceiling(_panel.ActualHeight * scaleY), MinPhysicalPx, MaxPhysicalPx));
        }

        return (
            Math.Clamp(fallbackWidthPx, MinPhysicalPx, MaxPhysicalPx),
            Math.Clamp(fallbackHeightPx, MinPhysicalPx, MaxPhysicalPx));
    }

    private void AttachSwapChain(IntPtr swapChainPtr)
    {
        if (swapChainPtr == IntPtr.Zero)
        {
            int detachHr = SwapChainBinder.Detach(_panel);
            if (detachHr < 0)
                AppLog.Debug(LogLayer.Native, nameof(SeekThumbnailEngine), $"SwapChainBinder.Detach returned 0x{detachHr:X8}");
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
            return;
        }

        int hr = SwapChainBinder.Attach(_panel, swapChainPtr);
        if (hr >= 0)
        {
            Marshal.AddRef(swapChainPtr);
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
            _currentSwapChainPtr = swapChainPtr;
            ApplyScale();
        }
        else
        {
            AppLog.Warn(LogLayer.Native, nameof(SeekThumbnailEngine), $"Preview SwapChainBinder.Attach failed (0x{hr:X8})");
        }
    }

    private void ApplyScale()
    {
        if (_currentSwapChainPtr == IntPtr.Zero)
            return;

        int hr = SwapChainBinder.ApplyScale(_currentSwapChainPtr, _panel.CompositionScaleX, _panel.CompositionScaleY);
        if (hr < 0)
            AppLog.Debug(LogLayer.Native, nameof(SeekThumbnailEngine), $"Preview SwapChainBinder.ApplyScale returned 0x{hr:X8}");
    }

    private void SetPanelOpacity(double opacity, ulong loadId)
    {
        if (_dispatcher.HasThreadAccess)
        {
            if (Volatile.Read(ref _disposedFlag) == 0 && IsLoadCurrent(loadId))
                _panel.Opacity = opacity;
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (Volatile.Read(ref _disposedFlag) == 0 && IsLoadCurrent(loadId))
                _panel.Opacity = opacity;
        });
    }

    private bool IsLoadCurrent(ulong loadId)
    {
        lock (_gate)
            return loadId == _latestLoadCommandId;
    }

    private static void HandleLogMessage(MpvEventLogMessage message)
    {
        string? text = MpvUtf8.Read(message.Text)?.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        string prefix = MpvUtf8.Read(message.Prefix) ?? "libmpv-preview";
        string level = MpvUtf8.Read(message.Level) ?? "warn";

        if (string.Equals(prefix, "vo/gpu/d3d11", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Failed to query swap chain's output information", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(prefix, "ffmpeg/video", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Multiple Dolby Vision RPUs found in one AU", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(level, "fatal", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(level, "error", StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Warn(LogLayer.Mpv, prefix, text);
        }
        else
        {
            AppLog.Debug(LogLayer.Mpv, prefix, text);
        }
    }

    public void Dispose()
    {
        IntPtr ctx;
        Thread? eventThread;
        lock (_gate)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
                return;

            Volatile.Write(ref _shuttingDownFlag, 1);
            ctx = Volatile.Read(ref _ctxHandle);
            eventThread = _eventThread;
            _eventThread = null;
        }

        _panel.Loaded -= OnPanelLoaded;
        _panel.SizeChanged -= OnPanelSizeChanged;
        _panel.CompositionScaleChanged -= OnPanelCompositionScaleChanged;

        if (_dispatcher.HasThreadAccess)
        {
            _panel.Opacity = 0.0;
            ReleaseSwapChainPtr(ref _pendingSwapChainPtr);
            if (_currentSwapChainPtr != IntPtr.Zero)
            {
                _ = SwapChainBinder.Detach(_panel);
                ReleaseSwapChainPtr(ref _currentSwapChainPtr);
            }
        }
        else
        {
            ReleaseSwapChainPtr(ref _pendingSwapChainPtr);
            ReleaseSwapChainPtr(ref _currentSwapChainPtr);
        }

        if (ctx == IntPtr.Zero)
            return;

        if (!TrySendQuit(ctx))
        {
            Volatile.Write(ref _forceExitEventLoopFlag, 1);
            MpvNative.mpv_wakeup(ctx);
        }

        bool stopped = eventThread is null || eventThread.Join(1500);
        Volatile.Write(ref _ctxHandle, IntPtr.Zero);

        if (stopped)
            MpvNative.mpv_terminate_destroy(ctx);
        else
            AppLog.Warn(nameof(SeekThumbnailEngine), "Preview mpv event thread did not stop within 1.5s; leaking handle to avoid use-after-free.");
    }

    private IntPtr GetLiveContext() =>
        Volatile.Read(ref _shuttingDownFlag) != 0 || Volatile.Read(ref _disposedFlag) != 0
            ? IntPtr.Zero
            : Volatile.Read(ref _ctxHandle);

    private static void ReleaseSwapChainPtr(ref IntPtr ptr)
    {
        IntPtr previous = ptr;
        ptr = IntPtr.Zero;
        if (previous != IntPtr.Zero)
            Marshal.Release(previous);
    }

    private unsafe bool CommandAsync(params string[] args) =>
        CommandAsyncWithReply(0, args);

    private unsafe bool CommandAsyncWithReply(ulong replyUserdata, params string[] args)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero || args.Length == 0)
            return false;

        IntPtr* nativeArgs = stackalloc IntPtr[args.Length + 1];
        for (int i = 0; i <= args.Length; i++)
            nativeArgs[i] = IntPtr.Zero;

        try
        {
            for (int i = 0; i < args.Length; i++)
                nativeArgs[i] = MpvUtf8.Alloc(args[i]);

            return MpvNative.mpv_command_async(ctx, replyUserdata, nativeArgs) >= 0;
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
                MpvUtf8.Free(nativeArgs[i]);
        }
    }

    private unsafe void SetPropertyString(string name, string value)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        IntPtr namePtr = MpvUtf8.Alloc(name);
        IntPtr valuePtr = MpvUtf8.Alloc(value);
        try
        {
            IntPtr* valueSlot = &valuePtr;
            _ = MpvNative.mpv_set_property_async(ctx, 0, namePtr, MpvFormat.String, (IntPtr)valueSlot);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
            MpvUtf8.Free(valuePtr);
        }
    }

    private static unsafe bool TrySendQuit(IntPtr ctx)
    {
        IntPtr quitPtr = MpvUtf8.Alloc("quit");
        try
        {
            IntPtr* args = stackalloc IntPtr[2];
            args[0] = quitPtr;
            args[1] = IntPtr.Zero;
            return MpvNative.mpv_command_async(ctx, 0, args) >= 0;
        }
        finally
        {
            MpvUtf8.Free(quitPtr);
        }
    }

    private static void SetOption(IntPtr ctx, string name, string value)
    {
        IntPtr namePtr = MpvUtf8.Alloc(name);
        IntPtr valuePtr = MpvUtf8.Alloc(value);
        try
        {
            int err = MpvNative.mpv_set_option_string(ctx, namePtr, valuePtr);
            if (err < 0)
                AppLog.Warn(nameof(SeekThumbnailEngine), $"mpv_set_option_string('{name}') returned {FormatError(err)}");
        }
        finally
        {
            MpvUtf8.Free(namePtr);
            MpvUtf8.Free(valuePtr);
        }
    }

    private static void Observe(IntPtr ctx, string name, ulong tag, MpvFormat format)
    {
        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            _ = MpvNative.mpv_observe_property(ctx, tag, namePtr, format);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    private static void RequestLogMessages(IntPtr ctx, string minLevel)
    {
        IntPtr levelPtr = MpvUtf8.Alloc(minLevel);
        try
        {
            _ = MpvNative.mpv_request_log_messages(ctx, levelPtr);
        }
        finally
        {
            MpvUtf8.Free(levelPtr);
        }
    }

    private static bool TryGetInt64(IntPtr ctx, string name, out long value)
    {
        value = 0;
        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            return MpvNative.mpv_get_property_int64(ctx, namePtr, MpvFormat.Int64, out value) >= 0;
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    private static string FormatError(int error)
    {
        string? message = MpvUtf8.Read(MpvNative.mpv_error_string(error));
        return string.IsNullOrWhiteSpace(message) ? error.ToString(CultureInfo.InvariantCulture) : $"{error}: {message}";
    }
}

