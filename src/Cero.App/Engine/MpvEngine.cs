using System.Globalization;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Mpv;

namespace Cero.App.Engine;

/// <summary>Manages the libmpv handle, background event thread, typed async commands, and cached snapshots.</summary>
public sealed class MpvEngine : IMediaEngine
{
    private const ulong TagSwapChain = 1;
    private const ulong TagTimePos = 2;
    private const ulong TagDuration = 3;
    private const ulong TagPause = 4;
    private const ulong TagVolume = 5;
    private const ulong TagMute = 6;
    private const ulong TagChapter = 7;
    private const ulong TagTrackCount = 8;
    private const ulong TagVideoDisplayWidth = 9;
    private const ulong TagVideoDisplayHeight = 10;
    private const ulong TagSid = 11;
    private const ulong TagAid = 12;

    private const double TimePosThrottleSeconds = 0.05;

    private readonly Lock _initGate = new();
    private IntPtr _ctxHandle;
    private Thread? _eventThread;
    private int _disposedFlag;
    private int _shuttingDownFlag;
    private double _lastEventTimePos = -1.0;

    private volatile IReadOnlyList<TrackItem> _audioTracks = [];
    private volatile IReadOnlyList<TrackItem> _subtitleTracks = [];
    private volatile IReadOnlyList<ChapterItem> _chapters = [];
    private long _currentChapterIndex = -1;
    private int _lastVideoDisplayWidth;
    private int _lastVideoDisplayHeight;
    private double _lastVideoBitrateBps;
    private double _lastAudioBitrateBps;

    public bool IsInitialized => Volatile.Read(ref _ctxHandle) != IntPtr.Zero && Volatile.Read(ref _disposedFlag) == 0;

    public IReadOnlyList<TrackItem> AudioTracks => _audioTracks;
    public IReadOnlyList<TrackItem> SubtitleTracks => _subtitleTracks;
    public IReadOnlyList<ChapterItem> Chapters => _chapters;
    public long CurrentChapterIndex => Interlocked.Read(ref _currentChapterIndex);

    public event Action<IntPtr>? SwapChainChanged;
    public event Action<double>? TimePosChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PauseChanged;
    public event Action<double>? VolumeChanged;
    public event Action<bool>? MuteChanged;
    public event Action? TracksChanged;
    public event Action<long, IReadOnlyList<ChapterItem>>? ChaptersChanged;
    public event Action<int, int>? VideoSizeChanged;
    public event Action? FileLoaded;
    public event Action? FileEnded;
    public event Action<string>? FileFailed;
    public event Action? PlaybackRestarted;

    public void Initialize(
        int physicalWidthPx,
        int physicalHeightPx,
        VideoOutputMode videoOutput = VideoOutputMode.GpuNext,
        VideoProfileMode videoProfile = VideoProfileMode.Default)
    {
        IntPtr initialSwapChainPtr = IntPtr.Zero;

        lock (_initGate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposedFlag) != 0, this);
            if (IsInitialized)
                return;

            int safeW = Math.Max(1, physicalWidthPx);
            int safeH = Math.Max(1, physicalHeightPx);

            IntPtr ctx = MpvNative.mpv_create();
            if (ctx == IntPtr.Zero)
                throw new InvalidOperationException("mpv_create() returned null. Ensure x64 libmpv-2.dll is next to Cero.exe.");

            try
            {
                SetOption(ctx, "config", "no");
                SetOption(ctx, "load-scripts", "no");
                SetOption(ctx, "osc", "no");
                SetOption(ctx, "input-default-bindings", "no");
                SetOption(ctx, "osd-level", "0");
                SetOption(ctx, "save-position-on-quit", "no");
                SetOption(ctx, "ytdl", "no");

                if (videoProfile != VideoProfileMode.Default)
                    SetOption(ctx, "profile", videoProfile.ToMpvValue());

                SetOption(ctx, "vo", videoOutput.ToMpvValue());
                SetOption(ctx, "gpu-context", "d3d11");
                SetOption(ctx, "d3d11-output-mode", "composition");
                SetOption(ctx, "d3d11-composition-size", $"{safeW}x{safeH}");

                try
                {
                    Directory.CreateDirectory(AppPaths.ShaderCacheDirectory);
                    SetOption(ctx, "gpu-shader-cache", "yes");
                    SetOption(ctx, "gpu-shader-cache-dir", AppPaths.ShaderCacheDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warn(nameof(MpvEngine), "Failed to prepare shader cache directory; continuing without disk cache", ex);
                }

                SetOption(ctx, "idle", "yes");
                SetOption(ctx, "force-window", "yes");
                SetOption(ctx, "keep-open", "no");
                SetOption(ctx, "hwdec", "auto-safe");
                SetOption(ctx, "audio-pitch-correction", "yes");
                SetOption(ctx, "hr-seek", "absolute");
                SetOption(ctx, "slang", "eng,en");
                SetOption(ctx, "screenshot-format", "png");
                SetOption(ctx, "screenshot-png-compression", "0");
                SetOption(ctx, "screenshot-high-bit-depth", "yes");
                SetOption(ctx, "screenshot-tag-colorspace", "no");
                SetOption(ctx, "screenshot-template", "%tY-%tm-%td %tH%tM%tS-%n");
                try
                {
                    Directory.CreateDirectory(AppPaths.FontsDirectory);
                    SetOption(ctx, "sub-fonts-dir", AppPaths.FontsDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warn(nameof(MpvEngine), $"Could not initialize subtitle fonts directory '{AppPaths.FontsDirectory}'", ex);
                }

                int initError = MpvNative.mpv_initialize(ctx);
                if (initError < 0)
                    throw new InvalidOperationException($"mpv_initialize failed ({FormatError(initError)}).");

#if DEBUG
                RequestLogMessages(ctx, "warn");
#else
                RequestLogMessages(ctx, "error");
#endif
                Observe(ctx, "display-swapchain", TagSwapChain, MpvFormat.Int64);
                Observe(ctx, "time-pos", TagTimePos, MpvFormat.Double);
                Observe(ctx, "duration", TagDuration, MpvFormat.Double);
                Observe(ctx, "pause", TagPause, MpvFormat.Flag);
                Observe(ctx, "volume", TagVolume, MpvFormat.Double);
                Observe(ctx, "mute", TagMute, MpvFormat.Flag);
                Observe(ctx, "chapter", TagChapter, MpvFormat.Int64);
                Observe(ctx, "track-list/count", TagTrackCount, MpvFormat.Int64);
                Observe(ctx, "video-params/dw", TagVideoDisplayWidth, MpvFormat.Int64);
                Observe(ctx, "video-params/dh", TagVideoDisplayHeight, MpvFormat.Int64);
                Observe(ctx, "sid", TagSid, MpvFormat.String);
                Observe(ctx, "aid", TagAid, MpvFormat.String);

                if (TryGetInt64(ctx, "display-swapchain", out long initialSwapChain) && initialSwapChain != 0)
                    initialSwapChainPtr = (IntPtr)initialSwapChain;

                Volatile.Write(ref _ctxHandle, ctx);
                _eventThread = new Thread(EventLoop)
                {
                    Name = "Cero-mpv-events",
                    IsBackground = true
                };
                _eventThread.Start();
            }
            catch
            {
                Volatile.Write(ref _ctxHandle, IntPtr.Zero);
                MpvNative.mpv_terminate_destroy(ctx);
                throw;
            }
        }

        if (initialSwapChainPtr != IntPtr.Zero)
            SwapChainChanged?.Invoke(initialSwapChainPtr);
    }

    public void LoadFile(string path, double? startSeconds = null)
    {
        Volatile.Write(ref _lastEventTimePos, -1.0);
        Volatile.Write(ref _lastVideoDisplayWidth, 0);
        Volatile.Write(ref _lastVideoDisplayHeight, 0);
        Volatile.Write(ref _lastVideoBitrateBps, 0);
        Volatile.Write(ref _lastAudioBitrateBps, 0);
        if (startSeconds is double start && double.IsFinite(start) && start > 0)
        {
            CommandAsync(
                "loadfile",
                path,
                "replace",
                "-1",
                $"start={start.ToString(CultureInfo.InvariantCulture)}");
            return;
        }

        CommandAsync("loadfile", path, "replace");
    }

    public void Stop()
    {
        Volatile.Write(ref _lastVideoBitrateBps, 0);
        Volatile.Write(ref _lastAudioBitrateBps, 0);
        CommandAsync("stop");
    }

    public void SetPaused(bool paused) => SetPropertyFlag("pause", paused);

    public void Seek(double seconds, string mode)
    {
        if (!double.IsFinite(seconds))
            return;

        Volatile.Write(ref _lastEventTimePos, -1.0);
        CommandAsync("seek", seconds.ToString(CultureInfo.InvariantCulture), mode);
    }

    public void StepFrame(bool forward)
    {
        Volatile.Write(ref _lastEventTimePos, -1.0);
        if (forward)
            CommandAsync("frame-step", "1", "seek");
        else
            CommandAsync("frame-back-step");
    }

    public void AddSubtitle(string path) => CommandAsync("sub-add", path, "select");

    public void AddAudio(string path) => CommandAsync("audio-add", path, "select");

    public void SetVolume(double volume)
    {
        if (double.IsFinite(volume))
            SetPropertyDouble("volume", volume);
    }

    public void SetMute(bool muted) => SetPropertyFlag("mute", muted);

    public void SetSpeed(double speed)
    {
        if (double.IsFinite(speed))
            SetPropertyDouble("speed", Math.Clamp(speed, 0.25, 4.0));
    }

    public void SetSubDelay(double seconds)
    {
        if (double.IsFinite(seconds))
            SetPropertyDouble("sub-delay", seconds);
    }

    public void SetAudioDelay(double seconds)
    {
        if (double.IsFinite(seconds))
            SetPropertyDouble("audio-delay", seconds);
    }

    public void SetSubTrack(string trackId) => SetProperty("sid", trackId);

    public void SetAudioTrack(string trackId) => SetProperty("aid", trackId);

    public void SetChapter(long chapterIndex) => SetPropertyInt64("chapter", chapterIndex);

    public string? TakeScreenshot()
    {
        if (!IsInitialized)
            return null;

        string screenshotsDir = ScreenshotPathBuilder.GetDefaultDirectory();
        try
        {
            Directory.CreateDirectory(screenshotsDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(nameof(MpvEngine), $"Could not ensure screenshots directory '{screenshotsDir}'", ex);
            return null;
        }

        ScreenshotTarget target = ScreenshotPathBuilder.Build(screenshotsDir, DateTimeOffset.Now);
        CommandAsync("screenshot-to-file", target.FullPath, "subtitles");
        return target.DisplayPath;
    }

    public void ExecuteRawCommand(string[] args)
    {
        if (!IsInitialized || args.Length == 0)
            return;

        CommandAsync(args);
    }

    public void SetShaders(bool enabled, IReadOnlyList<string> shaderPaths)
    {
        if (!IsInitialized)
            return;

        CommandAsync("change-list", "glsl-shaders", "clr", string.Empty);

        if (!enabled || shaderPaths.Count == 0)
            return;

        foreach (string path in shaderPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            if (File.Exists(path))
                CommandAsync("change-list", "glsl-shaders", "append", path);
            else
                AppLog.Warn(nameof(MpvEngine), $"Skipping missing shader file: '{path}'");
        }
    }

    public void SetCompositionSize(int physicalWidthPx, int physicalHeightPx)
    {
        int safeW = Math.Max(1, physicalWidthPx);
        int safeH = Math.Max(1, physicalHeightPx);
        SetProperty("d3d11-composition-size", $"{safeW}x{safeH}");
    }

    public void SetCompositionSizeSync(int physicalWidthPx, int physicalHeightPx)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        int safeW = Math.Max(1, physicalWidthPx);
        int safeH = Math.Max(1, physicalHeightPx);
        IntPtr namePtr = MpvUtf8.Alloc("d3d11-composition-size");
        IntPtr valuePtr = MpvUtf8.Alloc($"{safeW}x{safeH}");
        try
        {
            int err = MpvNative.mpv_set_property_string(ctx, namePtr, valuePtr);
            LogIfError("mpv_set_property_string", "d3d11-composition-size", err);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
            MpvUtf8.Free(valuePtr);
        }
    }

    public unsafe void SetProperty(string name, string value)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        IntPtr namePtr = MpvUtf8.Alloc(name);
        IntPtr valuePtr = MpvUtf8.Alloc(value);
        try
        {
            IntPtr* valueSlot = &valuePtr;
            int err = MpvNative.mpv_set_property_async(ctx, 0, namePtr, MpvFormat.String, (IntPtr)valueSlot);
            LogIfError("mpv_set_property_async", name, err);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
            MpvUtf8.Free(valuePtr);
        }
    }

    public unsafe void SetPropertyFlag(string name, bool value)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        IntPtr namePtr = MpvUtf8.Alloc(name);
        int flag = value ? 1 : 0;
        try
        {
            int err = MpvNative.mpv_set_property_async(ctx, 0, namePtr, MpvFormat.Flag, (IntPtr)(&flag));
            LogIfError("mpv_set_property_async", name, err);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    public unsafe void SetPropertyInt64(string name, long value)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            int err = MpvNative.mpv_set_property_async(ctx, 0, namePtr, MpvFormat.Int64, (IntPtr)(&value));
            LogIfError("mpv_set_property_async", name, err);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    public unsafe void SetPropertyDouble(string name, double value)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return;

        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            int err = MpvNative.mpv_set_property_async(ctx, 0, namePtr, MpvFormat.Double, (IntPtr)(&value));
            LogIfError("mpv_set_property_async", name, err);
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    public IReadOnlyList<AudioDeviceItem> GetAudioDevices()
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return AudioDeviceListParser.Parse("[]");

        return AudioDeviceListParser.Parse(GetString(ctx, "audio-device-list"));
    }

    public MediaStats GetStatsSnapshot()
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero)
            return MediaStats.Empty;

        double? liveVideoBitrate = GetDoubleOrNull(ctx, "video-bitrate");
        if (liveVideoBitrate is double vbr && vbr > 0)
            Volatile.Write(ref _lastVideoBitrateBps, vbr);
        else if (Volatile.Read(ref _lastVideoBitrateBps) is double cachedVbr && cachedVbr > 0)
            liveVideoBitrate = cachedVbr;

        double? liveAudioBitrate = GetDoubleOrNull(ctx, "audio-bitrate");
        if (liveAudioBitrate is double abr && abr > 0)
            Volatile.Write(ref _lastAudioBitrateBps, abr);
        else if (Volatile.Read(ref _lastAudioBitrateBps) is double cachedAbr && cachedAbr > 0)
            liveAudioBitrate = cachedAbr;

        return new MediaStats
        {
            FileName = GetString(ctx, "filename"),
            MediaTitle = GetString(ctx, "media-title"),
            FileSizeBytes = GetInt64OrNull(ctx, "file-size"),
            FileFormat = GetString(ctx, "file-format"),

            VideoFormat = GetString(ctx, "video-format"),
            VideoCodec = GetString(ctx, "video-codec"),
            VideoProfile = GetString(ctx, "video-params/profile"),
            HwDecCurrent = GetString(ctx, "hwdec-current"),
            ContainerFps = GetDoubleOrNull(ctx, "container-fps"),
            EstimatedVfFps = GetDoubleOrNull(ctx, "estimated-vf-fps"),
            WidthPx = GetInt64OrNull(ctx, "width"),
            HeightPx = GetInt64OrNull(ctx, "height"),
            ColorMatrix = GetString(ctx, "video-params/colormatrix"),
            Transfer = GetString(ctx, "video-params/gamma"),
            VideoBitrateBps = liveVideoBitrate,

            AudioCodecName = GetString(ctx, "audio-codec-name"),
            AudioLang = GetString(ctx, "current-tracks/audio/lang"),
            AudioChannels = GetInt64OrNull(ctx, "audio-params/channel-count"),
            AudioOutputChannels = GetInt64OrNull(ctx, "audio-out-params/channel-count"),
            AudioSampleRateHz = GetInt64OrNull(ctx, "audio-params/samplerate"),
            AudioOutputSampleRateHz = GetInt64OrNull(ctx, "audio-out-params/samplerate"),
            AudioBitrateBps = liveAudioBitrate,

            SubtitleCodec = GetString(ctx, "current-tracks/sub/codec"),
            SubtitleLang = GetString(ctx, "current-tracks/sub/lang")
        };
    }

    public void Dispose()
    {
        IntPtr ctx;
        Thread? eventThread;
        lock (_initGate)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
                return;

            Volatile.Write(ref _shuttingDownFlag, 1);
            ctx = Volatile.Read(ref _ctxHandle);
            eventThread = _eventThread;
            _eventThread = null;
        }

        if (ctx == IntPtr.Zero)
            return;

        // Ask libmpv to quit cleanly so vo/gpu-next/d3d11 and decoders tear down before mpv_terminate_destroy.
        if (!TrySendQuit(ctx))
            MpvNative.mpv_wakeup(ctx);

        bool stopped = eventThread is null || eventThread.Join(2000);
        Volatile.Write(ref _ctxHandle, IntPtr.Zero);

        if (stopped)
        {
            MpvNative.mpv_terminate_destroy(ctx);
        }
        else
        {
            AppLog.Warn(nameof(MpvEngine), "mpv event thread did not stop within 2s; leaking handle to avoid use-after-free.");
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

    private unsafe void EventLoop()
    {
        while (Volatile.Read(ref _ctxHandle) != IntPtr.Zero)
        {
            IntPtr ctx = Volatile.Read(ref _ctxHandle);
            if (ctx == IntPtr.Zero)
                break;

            try
            {
                IntPtr evPtr = MpvNative.mpv_wait_event(ctx, -1);
                if (evPtr == IntPtr.Zero)
                    continue;

                MpvEvent ev = *(MpvEvent*)evPtr;
                if (ev.EventId == MpvEventId.Shutdown)
                    break;

                if (Volatile.Read(ref _shuttingDownFlag) != 0)
                    continue;

                HandleEvent(ctx, ev);
            }
            catch (Exception ex)
            {
                // Keep the event loop alive even if an event subscriber throws.
                AppLog.Error(nameof(MpvEngine), "Unhandled exception in mpv event loop", ex);
            }
        }
    }

    private unsafe void HandleEvent(IntPtr ctx, MpvEvent ev)
    {
        switch (ev.EventId)
        {
            case MpvEventId.FileLoaded:
                RefreshTrackSnapshots(ctx);
                RefreshChapterSnapshot(ctx);
                RefreshVideoDisplaySize(ctx);
                FileLoaded?.Invoke();
                break;

            case MpvEventId.VideoReconfig:
                RefreshVideoDisplaySize(ctx);
                break;

            case MpvEventId.PlaybackRestart:
                PlaybackRestarted?.Invoke();
                break;

            case MpvEventId.EndFile when ev.Data != IntPtr.Zero:
                MpvEventEndFile endFile = *(MpvEventEndFile*)ev.Data;
                if (endFile.Reason == MpvEndFileReason.Eof)
                {
                    FileEnded?.Invoke();
                }
                else if (endFile.Reason == MpvEndFileReason.Error)
                {
                    string reason = endFile.Error < 0
                        ? $"The file could not be opened ({FormatError(endFile.Error)})."
                        : "The file could not be opened.";
                    AppLog.Warn(nameof(MpvEngine), $"mpv end-file error: {reason}");
                    FileFailed?.Invoke(reason);
                }
                break;

            case MpvEventId.LogMessage when ev.Data != IntPtr.Zero:
                HandleLogMessage(*(MpvEventLogMessage*)ev.Data);
                break;

            case MpvEventId.SetPropertyReply when ev.Error < 0:
                AppLog.Warn(nameof(MpvEngine), $"mpv_set_property_async failed asynchronously: {FormatError(ev.Error)}");
                break;

            case MpvEventId.CommandReply when ev.Error < 0:
                AppLog.Warn(nameof(MpvEngine), $"mpv_command_async failed asynchronously: {FormatError(ev.Error)}");
                break;

            case MpvEventId.QueueOverflow:
                AppLog.Warn(nameof(MpvEngine), "mpv event queue overflowed; some events were dropped.");
                break;

            case MpvEventId.PropertyChange when ev.Data != IntPtr.Zero:
                HandlePropertyChange(ctx, ev.ReplyUserdata, *(MpvEventProperty*)ev.Data);
                break;
        }
    }

    private static void HandleLogMessage(MpvEventLogMessage message)
    {
        string? text = MpvUtf8.Read(message.Text)?.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        string prefix = MpvUtf8.Read(message.Prefix) ?? "libmpv";
        string level = MpvUtf8.Read(message.Level) ?? "warn";

        // Composition swap chains have no HWND, so DXGI's output query always fails once on d3d11 vo init.
        if ((string.Equals(prefix, "vo/gpu-next/d3d11", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(prefix, "vo/gpu/d3d11", StringComparison.OrdinalIgnoreCase)) &&
            text.Contains("Failed to query swap chain's output information", StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Debug(LogLayer.Mpv, prefix, $"{text} (expected in composition mode)");
            return;
        }

        // Harmless bitstream warning that floods Debug mpv.log during rapid seeking on dual-RPU Dolby Vision files.
        if (string.Equals(prefix, "ffmpeg/video", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Multiple Dolby Vision RPUs found in one AU", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(level, "fatal", StringComparison.OrdinalIgnoreCase))
            AppLog.Fatal(LogLayer.Mpv, prefix, text);
        else if (string.Equals(level, "error", StringComparison.OrdinalIgnoreCase))
            AppLog.Error(LogLayer.Mpv, prefix, text);
        else
            AppLog.Warn(LogLayer.Mpv, prefix, text);
    }

    private unsafe void HandlePropertyChange(IntPtr ctx, ulong tag, MpvEventProperty prop)
    {
        if (prop.Data == IntPtr.Zero && tag is not (TagChapter or TagSid or TagAid))
            return;

        switch (tag)
        {
            case TagSwapChain when prop.Format == MpvFormat.Int64:
                IntPtr swapChainPtr = (IntPtr)(*(long*)prop.Data);
                SwapChainChanged?.Invoke(swapChainPtr);
                break;

            case TagTimePos when prop.Format == MpvFormat.Double:
                double pos = *(double*)prop.Data;
                if (double.IsFinite(pos) && Math.Abs(pos - Volatile.Read(ref _lastEventTimePos)) >= TimePosThrottleSeconds)
                {
                    Volatile.Write(ref _lastEventTimePos, pos);
                    TimePosChanged?.Invoke(pos);
                }
                break;

            case TagDuration when prop.Format == MpvFormat.Double:
                double duration = *(double*)prop.Data;
                if (double.IsFinite(duration))
                    DurationChanged?.Invoke(duration);
                break;

            case TagPause when prop.Format == MpvFormat.Flag:
                PauseChanged?.Invoke((*(int*)prop.Data) != 0);
                break;

            case TagVolume when prop.Format == MpvFormat.Double:
                double volume = *(double*)prop.Data;
                if (double.IsFinite(volume))
                    VolumeChanged?.Invoke(volume);
                break;

            case TagMute when prop.Format == MpvFormat.Flag:
                MuteChanged?.Invoke((*(int*)prop.Data) != 0);
                break;

            case TagChapter:
                long chapter = prop.Format == MpvFormat.Int64 ? *(long*)prop.Data : -1;
                Interlocked.Exchange(ref _currentChapterIndex, chapter);
                RefreshChapterSnapshot(ctx, chapter);
                break;

            case TagTrackCount:
            case TagSid:
            case TagAid:
                RefreshTrackSnapshots(ctx);
                break;

            case TagVideoDisplayWidth:
            case TagVideoDisplayHeight:
                RefreshVideoDisplaySize(ctx);
                break;
        }
    }

    private void RefreshVideoDisplaySize(IntPtr ctx)
    {
        if (!TryGetInt64(ctx, "video-params/dw", out long dw) ||
            !TryGetInt64(ctx, "video-params/dh", out long dh) ||
            dw <= 0 || dh <= 0 || dw > int.MaxValue || dh > int.MaxValue)
        {
            return;
        }

        int width = (int)dw;
        int height = (int)dh;
        if (width == Volatile.Read(ref _lastVideoDisplayWidth) &&
            height == Volatile.Read(ref _lastVideoDisplayHeight))
        {
            return;
        }

        Volatile.Write(ref _lastVideoDisplayWidth, width);
        Volatile.Write(ref _lastVideoDisplayHeight, height);
        VideoSizeChanged?.Invoke(width, height);
    }

    private void RefreshTrackSnapshots(IntPtr ctx)
    {
        string? trackListJson = GetString(ctx, "track-list");
        _audioTracks = TrackListParser.Parse(trackListJson, TrackKind.Audio);
        _subtitleTracks = TrackListParser.Parse(trackListJson, TrackKind.Subtitle);
        TracksChanged?.Invoke();

        // Emit container-header dimensions immediately so FitWindowToVideo doesn't wait for frame 0 DV/AV1 decode.
        if (Volatile.Read(ref _lastVideoDisplayWidth) == 0 &&
            TrackListParser.TryParseVideoDisplaySize(trackListJson, out int headerW, out int headerH))
        {
            Volatile.Write(ref _lastVideoDisplayWidth, headerW);
            Volatile.Write(ref _lastVideoDisplayHeight, headerH);
            VideoSizeChanged?.Invoke(headerW, headerH);
        }
    }

    private void RefreshChapterSnapshot(IntPtr ctx, long? chapterOverride = null)
    {
        string? chapterListJson = GetString(ctx, "chapter-list");
        IReadOnlyList<ChapterItem> chapters = ChapterListParser.Parse(chapterListJson);
        _chapters = chapters;

        long index = chapterOverride ?? (TryGetInt64(ctx, "chapter", out long ch) ? ch : -1);
        Interlocked.Exchange(ref _currentChapterIndex, index);
        ChaptersChanged?.Invoke(index, chapters);
    }

    private unsafe void CommandAsync(params string[] args)
    {
        IntPtr ctx = GetLiveContext();
        if (ctx == IntPtr.Zero || args.Length == 0)
            return;

        IntPtr* nativeArgs = stackalloc IntPtr[args.Length + 1];
        for (int i = 0; i <= args.Length; i++)
            nativeArgs[i] = IntPtr.Zero;

        try
        {
            for (int i = 0; i < args.Length; i++)
                nativeArgs[i] = MpvUtf8.Alloc(args[i]);

            int err = MpvNative.mpv_command_async(ctx, 0, nativeArgs);
            LogIfError("mpv_command_async", args[0], err);
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
                MpvUtf8.Free(nativeArgs[i]);
        }
    }

    private static void SetOption(IntPtr ctx, string name, string value)
    {
        IntPtr namePtr = MpvUtf8.Alloc(name);
        IntPtr valuePtr = MpvUtf8.Alloc(value);
        try
        {
            int err = MpvNative.mpv_set_option_string(ctx, namePtr, valuePtr);
            LogIfError("mpv_set_option_string", name, err);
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
            int err = MpvNative.mpv_observe_property(ctx, tag, namePtr, format);
            LogIfError("mpv_observe_property", name, err);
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
            int err = MpvNative.mpv_request_log_messages(ctx, levelPtr);
            LogIfError("mpv_request_log_messages", minLevel, err);
        }
        finally
        {
            MpvUtf8.Free(levelPtr);
        }
    }

    private static string? GetString(IntPtr ctx, string name)
    {
        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            IntPtr resultPtr = MpvNative.mpv_get_property_string(ctx, namePtr);
            if (resultPtr == IntPtr.Zero)
                return null;

            try
            {
                return MpvUtf8.Read(resultPtr);
            }
            finally
            {
                MpvNative.mpv_free(resultPtr);
            }
        }
        finally
        {
            MpvUtf8.Free(namePtr);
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

    private static long? GetInt64OrNull(IntPtr ctx, string name) =>
        TryGetInt64(ctx, name, out long value) ? value : null;

    private static double? GetDoubleOrNull(IntPtr ctx, string name)
    {
        IntPtr namePtr = MpvUtf8.Alloc(name);
        try
        {
            return MpvNative.mpv_get_property_double(ctx, namePtr, MpvFormat.Double, out double value) >= 0 &&
                   double.IsFinite(value)
                ? value
                : null;
        }
        finally
        {
            MpvUtf8.Free(namePtr);
        }
    }

    private IntPtr GetLiveContext() =>
        Volatile.Read(ref _shuttingDownFlag) != 0 || Volatile.Read(ref _disposedFlag) != 0
            ? IntPtr.Zero
            : Volatile.Read(ref _ctxHandle);

    private static void LogIfError(string call, string target, int error)
    {
        if (error < 0)
            AppLog.Warn(nameof(MpvEngine), $"{call}('{target}') returned {FormatError(error)}");
    }

    private static string FormatError(int error)
    {
        string? message = MpvUtf8.Read(MpvNative.mpv_error_string(error));
        return string.IsNullOrWhiteSpace(message) ? error.ToString(CultureInfo.InvariantCulture) : $"{error}: {message}";
    }
}

