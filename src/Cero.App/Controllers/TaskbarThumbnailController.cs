using System.Runtime.InteropServices;
using Cero.App.State;
using Cero.App.Windows;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;

namespace Cero.App.Controllers;

/// <summary>Manages the 3 Windows taskbar thumbnail preview buttons (Previous, Play/Pause, Next) via ITaskbarList3.</summary>
public sealed class TaskbarThumbnailController : IDisposable
{
    private const uint IdPrevious = 1001;
    private const uint IdPlayPause = 1002;
    private const uint IdNext = 1003;

    private readonly WindowChromeController _chrome;
    private readonly PlayerSession _session;
    private readonly TransportController _transport;
    private readonly PlaylistController _playlist;

    private IntPtr _taskbarPtr;
    private IntPtr _prevIcon;
    private IntPtr _playIcon;
    private IntPtr _pauseIcon;
    private IntPtr _nextIcon;
    private bool _buttonsAdded;
    private bool _disposed;

    public TaskbarThumbnailController(
        WindowChromeController chrome,
        PlayerSession session,
        TransportController transport,
        PlaylistController playlist)
    {
        _chrome = chrome;
        _session = session;
        _transport = transport;
        _playlist = playlist;

        _chrome.TaskbarButtonCreated += OnTaskbarButtonCreated;
        _chrome.TaskbarButtonClicked += OnTaskbarButtonClicked;
        _session.StateChanged += UpdateButtons;
    }

    private void OnTaskbarButtonCreated()
    {
        if (_disposed)
            return;

        TryInitializeAndAddButtons();
    }

    private void TryInitializeAndAddButtons()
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

        if (!_buttonsAdded)
        {
            ThumbButton[] buttons = BuildButtons();
            int hr = TaskbarNative.AddButtons(_taskbarPtr, hwnd, buttons);
            if (hr >= 0)
                _buttonsAdded = true;
            else
                AppLog.Warn(LogLayer.Native, nameof(TaskbarThumbnailController), $"ThumbBarAddButtons failed (HRESULT 0x{hr:X8})");
        }
        else
        {
            UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        if (_disposed || !_buttonsAdded || _taskbarPtr == IntPtr.Zero)
            return;

        IntPtr hwnd = _chrome.Hwnd;
        if (hwnd == IntPtr.Zero)
            return;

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
        if (_playIcon != IntPtr.Zero)
            return;

        int size = Math.Clamp((int)Math.Round(16.0 * _chrome.GetDpiScale()), 16, 48);
        string iconDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Taskbar");

        _prevIcon = LoadTaskbarIcon(Path.Combine(iconDir, "prev.ico"), size);
        _playIcon = LoadTaskbarIcon(Path.Combine(iconDir, "play.ico"), size);
        _pauseIcon = LoadTaskbarIcon(Path.Combine(iconDir, "pause.ico"), size);
        _nextIcon = LoadTaskbarIcon(Path.Combine(iconDir, "next.ico"), size);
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
        _session.StateChanged -= UpdateButtons;

        if (_prevIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_prevIcon); _prevIcon = IntPtr.Zero; }
        if (_playIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_playIcon); _playIcon = IntPtr.Zero; }
        if (_pauseIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_pauseIcon); _pauseIcon = IntPtr.Zero; }
        if (_nextIcon != IntPtr.Zero) { GdiNative.DestroyIcon(_nextIcon); _nextIcon = IntPtr.Zero; }

        if (_taskbarPtr != IntPtr.Zero)
        {
            Marshal.Release(_taskbarPtr);
            _taskbarPtr = IntPtr.Zero;
        }
    }
}

