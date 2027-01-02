using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.App.Windows;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;
using Windows.System;
using Windows.UI.Core;

namespace Cero.App.Controllers;

/// <summary>Routes rebindable single-key and Ctrl/Shift/Alt chord shortcuts using PlayerSession as source of truth.</summary>
public sealed class KeyboardController : IDisposable
{
    private const double SpeedStep = 0.1;
    private const double HoldBoostSpeed = 2.0;
    private const int SpaceHoldThresholdMs = 250;

    private readonly IMediaEngine _engine;
    private double _volumeStep = 5.0;
    private double _audioDelayStepSeconds = 0.1;
    private double _subDelayStepSeconds = 0.1;
    private readonly PlayerSession _session;
    private readonly WindowChromeController _chrome;
    private readonly TransportController _transport;
    private readonly VolumeController _volume;
    private readonly TrackController _tracks;
    private readonly PlaylistController _playlist;
    private readonly StatsOverlay _statsOverlay;
    private readonly ToastController _toast;
    private readonly Action _togglePlaylist;
    private readonly Action _toggleLoopFile;
    private readonly Action _takeScreenshot;
    private readonly Action _cycleShaders;
    private readonly Action _toggleAlwaysOnTop;
    private readonly Action _toggleCompactOverlay;
    private readonly ShortcutsOverlay _shortcutsOverlay;
    private readonly Action _openFile;
    private readonly Action _openSettings;
    private readonly Action _closeWindow;
    private readonly DispatcherTimer _spaceHoldTimer;

    private IReadOnlyDictionary<ShortcutChord, ShortcutAction> _keymap = new Dictionary<ShortcutChord, ShortcutAction>();
    private IReadOnlyDictionary<ShortcutChord, CustomShortcut> _customKeymap = new Dictionary<ShortcutChord, CustomShortcut>();
    private bool _spaceDown;
    private bool _spaceStartedWhilePlaying;
    private bool _spaceBoostActive;
    private bool _spaceBoostChangedSpeed;
    private double _speedBeforeBoost = 1.0;
    private bool _disposed;

    public KeyboardController(
        IMediaEngine engine,
        PlayerSession session,
        WindowChromeController chrome,
        TransportController transport,
        VolumeController volume,
        TrackController tracks,
        PlaylistController playlist,
        StatsOverlay statsOverlay,
        ToastController toast,
        Action togglePlaylist,
        Action toggleLoopFile,
        Action takeScreenshot,
        Action cycleShaders,
        Action toggleAlwaysOnTop,
        Action toggleCompactOverlay,
        ShortcutsOverlay shortcutsOverlay,
        Action openFile,
        Action openSettings,
        Action closeWindow)
    {
        _engine = engine;
        _session = session;
        _chrome = chrome;
        _transport = transport;
        _volume = volume;
        _tracks = tracks;
        _playlist = playlist;
        _statsOverlay = statsOverlay;
        _toast = toast;
        _togglePlaylist = togglePlaylist;
        _toggleLoopFile = toggleLoopFile;
        _takeScreenshot = takeScreenshot;
        _cycleShaders = cycleShaders;
        _toggleAlwaysOnTop = toggleAlwaysOnTop;
        _toggleCompactOverlay = toggleCompactOverlay;
        _shortcutsOverlay = shortcutsOverlay;
        _openFile = openFile;
        _openSettings = openSettings;
        _closeWindow = closeWindow;

        _spaceHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SpaceHoldThresholdMs) };
        _spaceHoldTimer.Tick += OnSpaceHoldTick;
    }

    public void UpdateKeymap(Preferences preferences)
    {
        _volumeStep = preferences.VolumeStepPercent;
        _audioDelayStepSeconds = preferences.AudioDelayStepMs / 1000.0;
        _subDelayStepSeconds = preferences.SubDelayStepMs / 1000.0;
        _keymap = VirtualKeyMapper.ResolveAllChords(preferences);
        _customKeymap = VirtualKeyMapper.ResolveAllCustomChords(preferences);
    }

    public bool HandleKeyDown(KeyRoutedEventArgs e)
    {
        bool ctrl = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        bool alt = IsKeyDown(VirtualKey.Menu);

        // Escape closes shortcuts overlay, then info overlay (Toggle or Auto-hide), then exits fullscreen.
        if (e.Key == VirtualKey.Escape)
        {
            if (!ctrl && !shift && !alt)
            {
                if (_shortcutsOverlay.HideIfOpen())
                {
                    e.Handled = true;
                    return true;
                }

                if (_statsOverlay.HideIfOpen())
                {
                    e.Handled = true;
                    return true;
                }

                if (_chrome.IsFullscreen)
                {
                    _chrome.SetFullscreen(false);
                    e.Handled = true;
                    return true;
                }

                if (_chrome.IsCompactOverlay)
                {
                    _toggleCompactOverlay();
                    e.Handled = true;
                    return true;
                }
            }

            return false;
        }

        var chord = new ShortcutChord(ctrl, shift, alt, e.Key);
        if (_keymap.TryGetValue(chord, out ShortcutAction action))
        {
            if (!_session.HasMedia && !IsEmptyStateAction(action, _shortcutsOverlay.IsOpen))
                return false;

            // Hold Space for temporary 2x speed (tap toggles play/pause on release when playing; resumes immediately when paused).
            if (action == ShortcutAction.PlayPause && !ctrl && !shift && !alt && e.Key == VirtualKey.Space)
            {
                if (_spaceDown)
                {
                    e.Handled = true;
                    return true;
                }

                _spaceDown = true;
                if (_session.IsPaused)
                {
                    _spaceStartedWhilePlaying = false;
                    _transport.TogglePlayPause();
                }
                else
                {
                    _spaceStartedWhilePlaying = true;
                    _spaceHoldTimer.Stop();
                    _spaceHoldTimer.Start();
                }

                e.Handled = true;
                return true;
            }

            ExecuteAction(action);
            e.Handled = true;
            return true;
        }

        if (!_session.HasMedia)
            return false;

        if (_customKeymap.TryGetValue(chord, out CustomShortcut? custom))
        {
            ExecuteCustomShortcut(custom);
            e.Handled = true;
            return true;
        }

        return false;
    }

    public bool HandleKeyUp(KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Space || !_spaceDown)
            return false;

        _spaceHoldTimer.Stop();
        bool wasBoost = _spaceBoostActive;
        bool changedSpeed = _spaceBoostChangedSpeed;
        bool wasPlayingStart = _spaceStartedWhilePlaying;
        _spaceDown = false;
        _spaceBoostActive = false;
        _spaceBoostChangedSpeed = false;
        _spaceStartedWhilePlaying = false;

        if (wasBoost)
        {
            if (changedSpeed && _session.HasMedia)
            {
                _session.Speed = _speedBeforeBoost;
                _engine.SetSpeed(_speedBeforeBoost);
                _session.NotifyChanged();
                _toast.Show($"Speed {_speedBeforeBoost:0.##}x", icon: AppIconId.Speed);
            }
        }
        else if (wasPlayingStart && _session.HasMedia)
        {
            _transport.TogglePlayPause();
        }

        e.Handled = true;
        return true;
    }

    public void CancelSpaceHold(bool restoreSpeed = true)
    {
        _spaceHoldTimer.Stop();
        bool wasBoost = _spaceBoostActive;
        bool changedSpeed = _spaceBoostChangedSpeed;
        _spaceDown = false;
        _spaceBoostActive = false;
        _spaceBoostChangedSpeed = false;
        _spaceStartedWhilePlaying = false;

        if (wasBoost && changedSpeed && restoreSpeed && _session.HasMedia)
        {
            _session.Speed = _speedBeforeBoost;
            _engine.SetSpeed(_speedBeforeBoost);
            _session.NotifyChanged();
        }
    }

    private void OnSpaceHoldTick(object? sender, object e)
    {
        _spaceHoldTimer.Stop();
        if (_disposed || !_spaceDown || !_spaceStartedWhilePlaying || !_session.HasMedia || _session.IsPaused)
            return;

        _spaceBoostActive = true;
        _speedBeforeBoost = _session.Speed;
        if (Math.Abs(_session.Speed - HoldBoostSpeed) >= 0.01)
        {
            _spaceBoostChangedSpeed = true;
            _session.Speed = HoldBoostSpeed;
            _engine.SetSpeed(HoldBoostSpeed);
            _session.NotifyChanged();
            _toast.Show($"Speed {HoldBoostSpeed:0.##}x", icon: AppIconId.Speed);
        }
        else
        {
            _spaceBoostChangedSpeed = false;
        }
    }

    private static bool IsEmptyStateAction(ShortcutAction action, bool shortcutsOverlayOpen) =>
        action is ShortcutAction.OpenFile or ShortcutAction.OpenSettings or ShortcutAction.CloseWindow ||
        (shortcutsOverlayOpen && action == ShortcutAction.ToggleShortcutsOverlay);

    private void ExecuteCustomShortcut(CustomShortcut custom)
    {
        IReadOnlyList<string[]> commands = MpvCommandParser.SplitCommands(custom.Command);
        if (commands.Count == 0)
        {
            AppLog.Warn(nameof(KeyboardController), $"Custom shortcut '{custom.Label}' has no executable mpv command.");
            return;
        }

        foreach (string[] args in commands)
        {
            if (!MpvCommandValidator.ValidateArgs(args, out string error))
            {
                AppLog.Warn(nameof(KeyboardController), $"Blocked custom shortcut '{custom.Label}': {error}");
                return;
            }
        }

        foreach (string[] args in commands)
            _engine.ExecuteRawCommand(args);

        if (custom.ShowToast)
        {
            string rawToast = string.IsNullOrWhiteSpace(custom.ToastMessage) ? custom.Label : custom.ToastMessage;
            string safeToast = ToastTextSanitizer.Sanitize(rawToast);
            if (!string.IsNullOrEmpty(safeToast))
                _toast.Show(safeToast);
        }
    }

    private void ExecuteAction(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.PlayPause:
                _transport.TogglePlayPause();
                break;
            case ShortcutAction.SeekBack:
                _transport.SeekRelative(-1);
                break;
            case ShortcutAction.SeekForward:
                _transport.SeekRelative(1);
                break;
            case ShortcutAction.FrameBack:
                _engine.StepFrame(forward: false);
                break;
            case ShortcutAction.FrameForward:
                _engine.StepFrame(forward: true);
                break;
            case ShortcutAction.VolumeUp:
                _volume.AdjustVolume(_volumeStep);
                break;
            case ShortcutAction.VolumeDown:
                _volume.AdjustVolume(-_volumeStep);
                break;
            case ShortcutAction.Mute:
                _volume.ToggleMute();
                break;
            case ShortcutAction.Fullscreen:
                _chrome.ToggleFullscreen();
                break;
            case ShortcutAction.CycleSub:
                _tracks.CycleSubtitle();
                break;
            case ShortcutAction.CycleAudio:
                _tracks.CycleAudio();
                break;
            case ShortcutAction.CycleShaders:
                _cycleShaders();
                break;
            case ShortcutAction.SpeedDown:
                AdjustSpeed(-SpeedStep);
                break;
            case ShortcutAction.SpeedUp:
                AdjustSpeed(SpeedStep);
                break;
            case ShortcutAction.SubDelayDown:
                _tracks.AdjustSubtitleDelay(-_subDelayStepSeconds);
                break;
            case ShortcutAction.SubDelayUp:
                _tracks.AdjustSubtitleDelay(_subDelayStepSeconds);
                break;
            case ShortcutAction.AudioDelayDown:
                _tracks.AdjustAudioDelay(-_audioDelayStepSeconds);
                break;
            case ShortcutAction.AudioDelayUp:
                _tracks.AdjustAudioDelay(_audioDelayStepSeconds);
                break;
            case ShortcutAction.PreviousChapter:
                _tracks.StepChapter(-1);
                break;
            case ShortcutAction.NextChapter:
                _tracks.StepChapter(1);
                break;
            case ShortcutAction.PreviousFile:
                _playlist.PlayPrevious();
                break;
            case ShortcutAction.NextFile:
                _playlist.PlayNext();
                break;
            case ShortcutAction.TogglePlaylist:
                _togglePlaylist();
                break;
            case ShortcutAction.ToggleLoopFile:
                _toggleLoopFile();
                break;
            case ShortcutAction.Screenshot:
                _takeScreenshot();
                break;
            case ShortcutAction.OpenFile:
                _openFile();
                break;
            case ShortcutAction.OpenSettings:
                _openSettings();
                break;
            case ShortcutAction.ToggleStats:
                if (_session.HasMedia)
                    _statsOverlay.Toggle();
                break;
            case ShortcutAction.ToggleAlwaysOnTop:
                _toggleAlwaysOnTop();
                break;
            case ShortcutAction.ToggleCompactOverlay:
                if (_session.HasMedia || _chrome.IsCompactOverlay)
                    _toggleCompactOverlay();
                break;
            case ShortcutAction.ToggleShortcutsOverlay:
                _shortcutsOverlay.Toggle();
                break;
            case ShortcutAction.CloseWindow:
                _closeWindow();
                break;
        }
    }

    private void AdjustSpeed(double delta)
    {
        if (!_session.HasMedia)
            return;

        if (_spaceDown)
            CancelSpaceHold(restoreSpeed: false);

        double next = Math.Clamp(Math.Round(_session.Speed + delta, 2), 0.25, 4.0);
        _session.Speed = next;
        _engine.SetSpeed(next);
        _session.NotifyChanged();
        _toast.Show($"Speed {next:0.##}x", icon: AppIconId.Speed);
    }

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _spaceHoldTimer.Stop();
        _spaceHoldTimer.Tick -= OnSpaceHoldTick;
        CancelSpaceHold(restoreSpeed: false);
    }
}
