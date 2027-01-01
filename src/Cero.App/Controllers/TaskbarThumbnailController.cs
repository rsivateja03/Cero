using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Cero.App.Engine;
using Cero.App.State;
using Cero.App.Windows;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;

namespace Cero.App.Controllers;

/// <summary>Manages Windows taskbar thumbnail preview buttons and playback progress via ITaskbarList3.</summary>
public sealed class TaskbarThumbnailController : IDisposable
{
    private const uint IdPrevious = 1001;
    private const uint IdPlayPause = 1002;
    private const uint IdNext = 1003;
    private const ulong ProgressTotal = 1000;
    private const long ProgressUpdateMinIntervalMs = 500;

    private readonly WindowChromeController _chrome;
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly TransportController _transport;
    private readonly PlaylistController _playlist;
    private readonly DispatcherQueue _dispatcher;

    private IntPtr _taskbarPtr;
    private IntPtr _prevIcon;
    private IntPtr _playIcon;
    private IntPtr _pauseIcon;
    private IntPtr _nextIcon;
    private int _lastIconSizePx;
    private uint _lastProgressState = uint.MaxValue;
    private ulong _lastProgressValue = ulong.MaxValue;
    private long _lastProgressTickMs;
    private long _latestTimePosBits;
    private int _progressUpdateQueued;
    private bool _buttonsAdded;
    private bool _disposed;

    public TaskbarThumbnailController(
        WindowChromeController chrome,
        IMediaEngine engine,
        PlayerSession session,
        TransportController transport,
        PlaylistController playlist,
        DispatcherQueue dispatcher)
    {
        _chrome = chrome;
        _engine = engine;
        _session = session;
        _transport = transport;
        _playlist = playlist;
        _dispatcher = dispatcher;

        _chrome.TaskbarButtonCreated += OnTaskbarButtonCreated;
        _chrome.TaskbarButtonClicked += OnTaskbarButtonClicked;
        _session.StateChanged += OnSessionStateChanged;
        _engine.TimePosChanged += OnTimePosChanged;
    }

    private void OnTaskbarButtonCreated()
    {
        if (_disposed)
            return;

        TryInitializeAndAddButtons(isTaskbarRecreated: true);
    }

    private void TryInitializeAndAddButtons(bool isTaskbarRecreated = false)
    {
        IntPtr hwnd = _chrome.Hwnd;
        if (hwnd == IntPtr.Zero)
            return;

        if (_taskbarPtr == IntPtr.Zero && !TaskbarNative.TryCreate(out _taskbarPtr))
        {
            AppLog.Warn(LogLayer.Native, nameof(TaskbarThumbnailController), "Could not create ITaskbarList3 instance.");
            return;
        }

        EnsureIcons();

        ThumbButton[] buttons = BuildButtons();
        int hr = TaskbarNative.AddButtons(_taskbarPtr, hwnd, buttons);
        if (hr >= 0)
        {
            _buttonsAdded = true;
            UpdateProgress(force: true);
            return;
        }

        // On Explorer restart, recreate ITaskbarList3 and retry AddButtons before assuming a duplicate message.
        if (isTaskbarRecreated && TaskbarNative.TryCreate(out IntPtr freshPtr))
        {
            Marshal.Release(_taskbarPtr);
            _taskbarPtr = freshPtr;
            int retryHr = TaskbarNative.AddButtons(_taskbarPtr, hwnd, buttons);
            if (retryHr >= 0)
            {
                _buttonsAdded = true;
                UpdateProgress(force: true);
                return;
            }
            hr = retryHr;
        }

        // Duplicate TaskbarButtonCreated on the same Explorer instance: buttons already exist; keep updating them.
        if (_buttonsAdded)
        {
            UpdateButtons();
            UpdateProgress(force: true);
            return;
        }

        AppLog.Warn(LogLayer.Native, nameof(TaskbarThumbnailController), $"ThumbBarAddButtons failed (HRESULT 0x{hr:X8})");
    }

    private void OnSessionStateChanged()
    {
        UpdateButtons();
        UpdateProgress(force: false);
    }

    private void OnTimePosChanged(double seconds)
    {
        if (_disposed || !_buttonsAdded || _taskbarPtr == IntPtr.Zero)
            return;

        if (double.IsFinite(seconds) && seconds >= 0)
            Volatile.Write(ref _latestTimePosBits, BitConverter.DoubleToInt64Bits(seconds));

        if (Interlocked.Exchange(ref _progressUpdateQueued, 1) != 0)
            return;

        bool enqueued = _dispatcher.TryEnqueue(() =>
        {
            Volatile.Write(ref _progressUpdateQueued, 0);
            UpdateProgress(force: false);
        });
        if (!enqueued)
            Volatile.Write(ref _progressUpdateQueued, 0);
    }

    private void UpdateProgress(bool force)
    {
        if (_disposed || _taskbarPtr == IntPtr.Zero)
            return;

        IntPtr hwnd = _chrome.Hwnd;
        if (hwnd == IntPtr.Zero)
            return;

        double duration = _session.DurationSeconds;
        bool hasProgress = _session.HasMedia && double.IsFinite(duration) && duration > 0;
        uint state = !hasProgress
            ? TaskbarNative.TbpfNoProgress
            : _session.IsPaused ? TaskbarNative.TbpfPaused : TaskbarNative.TbpfNormal;

        if (state == TaskbarNative.TbpfNoProgress)
        {
            if (force || _lastProgressState != TaskbarNative.TbpfNoProgress)
            {
                _ = TaskbarNative.SetProgressState(_taskbarPtr, hwnd, TaskbarNative.TbpfNoProgress);
                _lastProgressState = TaskbarNative.TbpfNoProgress;
                _lastProgressValue = ulong.MaxValue;
                Volatile.Write(ref _latestTimePosBits, 0);
            }
            return;
        }

        double pos = BitConverter.Int64BitsToDouble(Volatile.Read(ref _latestTimePosBits));
        if (!double.IsFinite(pos) || pos <= 0)
            pos = _session.PositionSeconds;
        double fraction = double.IsFinite(pos) ? Math.Clamp(pos / duration, 0.0, 1.0) : 0.0;
        ulong completed = (ulong)Math.Round(fraction * ProgressTotal);
        long nowMs = Environment.TickCount64;
        bool stateChanged = state != _lastProgressState;
        bool valueChanged = completed != _lastProgressValue &&
            (stateChanged || _lastProgressValue == ulong.MaxValue ||
             Math.Abs((long)completed - (long)_lastProgressValue) >= 5 ||
             (nowMs - _lastProgressTickMs) >= ProgressUpdateMinIntervalMs);

        if (force || stateChanged)
        {
            _ = TaskbarNative.SetProgressState(_taskbarPtr, hwnd, state);
            _lastProgressState = state;
        }

        if (force || stateChanged || valueChanged)
        {
            _ = TaskbarNative.SetProgressValue(_taskbarPtr, hwnd, completed, ProgressTotal);
            _lastProgressValue = completed;
            _lastProgressTickMs = nowMs;
        }
    }

    private void UpdateButtons()
    {
        if (_disposed || !_buttonsAdded || _taskbarPtr == IntPtr.Zero)
            return;

        IntPtr hwnd = _chrome.Hwnd;
        if (hwnd == IntPtr.Zero)
            return;

        EnsureIcons();
        ThumbButton[] buttons = BuildButtons();
        _ = TaskbarNative.UpdateButtons(_taskbarPtr, hwnd, buttons);
    }

    private ThumbButton[] BuildButtons()
    {
        bool hasMedia = _session.HasMedia;
        bool isPaused = _session.IsPaused;

        var prev = new ThumbButton
        {
            Mask = TaskbarNative.ThbIcon | TaskbarNative.ThbTooltip | TaskbarNative.ThbFlags,
            Id = IdPrevious,
            Icon = _prevIcon,
            Flags = !hasMedia
                ? TaskbarNative.ThbfHidden
                : _session.CanPrevious ? TaskbarNative.ThbfEnabled : TaskbarNative.ThbfDisabled
        };
        TaskbarNative.SetTooltip(ref prev, "Previous");

        var playPause = new ThumbButton
        {
            Mask = TaskbarNative.ThbIcon | TaskbarNative.ThbTooltip | TaskbarNative.ThbFlags,
            Id = IdPlayPause,
            Icon = isPaused || !hasMedia ? _playIcon : _pauseIcon,
            Flags = hasMedia ? TaskbarNative.ThbfEnabled : TaskbarNative.ThbfHidden
        };
        TaskbarNative.SetTooltip(ref playPause, isPaused || !hasMedia ? "Play" : "Pause");

        var next = new ThumbButton
        {
            Mask = TaskbarNative.ThbIcon | TaskbarNative.ThbTooltip | TaskbarNative.ThbFlags,
            Id = IdNext,
            Icon = _nextIcon,
            Flags = !hasMedia
                ? TaskbarNative.ThbfHidden
                : _session.CanNext ? TaskbarNative.ThbfEnabled : TaskbarNative.ThbfDisabled
        };
        TaskbarNative.SetTooltip(ref next, "Next");

        return [prev, playPause, next];
    }

    private void OnTaskbarButtonClicked(uint buttonId)
    {
        if (_disposed)
            return;

        switch (buttonId)
        {
            case IdPrevious:
                _playlist.PlayPrevious();
                break;
            case IdPlayPause:
                _transport.TogglePlayPause();
                break;
            case IdNext:
                _playlist.PlayNext();
                break;
        }
    }

    private void EnsureIcons()
    {
        int size = Math.Clamp((int)Math.Round(16.0 * _chrome.GetDpiScale()), 16, 48);
        if (size == _lastIconSizePx)
            return;

        DestroyIcons();
        _lastIconSizePx = size;
        string iconDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Taskbar");

        _prevIcon = LoadTaskbarIcon(Path.Combine(iconDir, "prev.ico"), size);
        _playIcon = LoadTaskbarIcon(Path.Combine(iconDir, "play.ico"), size);
        _pauseIcon = LoadTaskbarIcon(Path.Combine(iconDir, "pause.ico"), size);
        _nextIcon = LoadTaskbarIcon(Path.Combine(iconDir, "next.ico"), size);
    }

    private void DestroyIcons()
    {
        if (_prevIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_prevIcon); _prevIcon = IntPtr.Zero; }
        if (_playIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_playIcon); _playIcon = IntPtr.Zero; }
        if (_pauseIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_pauseIcon); _pauseIcon = IntPtr.Zero; }
        if (_nextIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_nextIcon); _nextIcon = IntPtr.Zero; }
    }

    private static IntPtr LoadTaskbarIcon(string path, int sizePx)
    {
        IntPtr icon = TaskbarNative.LoadIconFromFile(path, sizePx);
        if (icon == IntPtr.Zero)
            AppLog.Warn(LogLayer.Native, nameof(TaskbarThumbnailController), $"Could not load taskbar icon '{path}'.");
        return icon;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _chrome.TaskbarButtonCreated -= OnTaskbarButtonCreated;
        _chrome.TaskbarButtonClicked -= OnTaskbarButtonClicked;
        _session.StateChanged -= OnSessionStateChanged;
        _engine.TimePosChanged -= OnTimePosChanged;

        DestroyIcons();

        if (_taskbarPtr != IntPtr.Zero)
        {
            if (_chrome.Hwnd != IntPtr.Zero)
                _ = TaskbarNative.SetProgressState(_taskbarPtr, _chrome.Hwnd, TaskbarNative.TbpfNoProgress);
            Marshal.Release(_taskbarPtr);
            _taskbarPtr = IntPtr.Zero;
        }
    }
}

