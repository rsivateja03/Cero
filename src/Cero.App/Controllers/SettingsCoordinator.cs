using Microsoft.UI.Dispatching;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.Windows;
using Cero.Core.Persistence;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Controllers;

/// <summary>Single subscriber to PreferencesStore.Changed; applies normalized snapshots to all subsystems on the UI thread.</summary>
public sealed class SettingsCoordinator : IDisposable
{
    private readonly PreferencesStore _store;
    private readonly IMediaEngine _engine;
    private readonly WindowChromeController _chrome;
    private readonly OsdController _osd;
    private readonly TopBarController _topBar;
    private readonly CursorController _cursor;
    private readonly StatsOverlay _stats;
    private readonly ToastController _toast;
    private readonly TransportController _transport;
    private readonly TimelineController _timeline;
    private readonly VolumeController _volume;
    private readonly TrackController _tracks;
    private readonly PlaylistController _playlist;
    private readonly KeyboardController _keyboard;
    private readonly AudioDisconnectWatcher _audioDisconnectWatcher;
    private readonly Action<Preferences> _applyOsdButtonVisibility;
    private readonly Action<IconStyleMode> _applyIconStyle;
    private readonly DispatcherQueue _dispatcher;

    private bool? _lastSubsOnByDefault;
    private string? _lastSubLangExceptions;
    private bool _disposed;

    public SettingsCoordinator(
        PreferencesStore store,
        IMediaEngine engine,
        WindowChromeController chrome,
        OsdController osd,
        TopBarController topBar,
        CursorController cursor,
        StatsOverlay stats,
        ToastController toast,
        TransportController transport,
        TimelineController timeline,
        VolumeController volume,
        TrackController tracks,
        PlaylistController playlist,
        KeyboardController keyboard,
        AudioDisconnectWatcher audioDisconnectWatcher,
        Action<Preferences> applyOsdButtonVisibility,
        Action<IconStyleMode> applyIconStyle,
        DispatcherQueue dispatcher)
    {
        _store = store;
        _engine = engine;
        _chrome = chrome;
        _osd = osd;
        _topBar = topBar;
        _cursor = cursor;
        _stats = stats;
        _toast = toast;
        _transport = transport;
        _timeline = timeline;
        _volume = volume;
        _tracks = tracks;
        _playlist = playlist;
        _keyboard = keyboard;
        _audioDisconnectWatcher = audioDisconnectWatcher;
        _applyOsdButtonVisibility = applyOsdButtonVisibility;
        _applyIconStyle = applyIconStyle;
        _dispatcher = dispatcher;

        _store.Changed += OnPreferencesChanged;
    }

    public void ApplyCurrent(bool allowAutofit = false)
    {
        if (_disposed)
            return;

        Apply(_store.Current, allowAutofit);
    }

    /// <summary>Applies only mpv engine and subtitle-position settings after deferred engine initialization.</summary>
    public void ApplyEngineCurrent()
    {
        if (_disposed || !_engine.IsInitialized)
            return;

        Preferences prefs = _store.Current;
        _lastSubsOnByDefault = prefs.SubsOnByDefault;
        _lastSubLangExceptions = prefs.SubLangExceptions;
        MpvSettingsSync.Apply(_engine, prefs, applySubtitlePos: false);
        _osd.UpdateSubtitlePosition();
    }

    private void OnPreferencesChanged(Preferences snapshot)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed)
                Apply(snapshot, allowAutofit: true);
        });
    }

    private void Apply(Preferences prefs, bool allowAutofit)
    {
        double osdDelay = prefs.OsdHideDelaySeconds;
        double cursorDelay = prefs.CursorHideDelaySeconds;

        double topInset = prefs.OsdLayout switch
        {
            OsdLayoutMode.SolidPanel => 48.0,
            OsdLayoutMode.FloatingPill => 50.0,
            _ => 56.0
        };
        double toastRightInset = prefs.OsdLayout == OsdLayoutMode.FloatingPill ? 8.0 : 16.0;
        _osd.ApplyPreferences(osdDelay, prefs.KeepOsdOnPause);
        _osd.ApplyOpacityPreferences(prefs.EdgeGradientOpacityPercent, prefs.PanelSurfaceOpacityPercent);
        _osd.ApplyLayout(prefs.OsdLayout);
        _osd.ApplyFloatingPillLength(prefs.FloatingPillLengthPercent);
        _osd.SetShowChapter(prefs.ShowChapterInTitleBar);
        _timeline.SetThumbnailsEnabled(prefs.ShowSeekThumbnails);
        _topBar.ApplyOpacityPreferences(prefs.EdgeGradientOpacityPercent, prefs.PanelSurfaceOpacityPercent);
        _topBar.ApplyLayout(prefs.OsdLayout);
        _topBar.SetHideDelay(osdDelay);
        _cursor.SetHideDelay(cursorDelay);
        _stats.SetTopInset(topInset);
        _stats.SetIconStyle(prefs.IconStyle);
        _stats.ApplyDisplayPreferences(prefs.StatsDisplayMode, prefs.StatsHideDelaySeconds);
        _toast.SetInsets(topInset, toastRightInset);
        _toast.SetDefaultDuration(prefs.ToastHideDelaySeconds);
        _toast.SetIconStyle(prefs.IconStyle);
        _transport.SetIconStyle(prefs.IconStyle);
        _volume.ApplyMaxVolume(prefs.MaxVolume);
        _volume.SetIconStyle(prefs.IconStyle);
        _playlist.SyncKeepOpen();
        _keyboard.UpdateKeymap(prefs);
        _audioDisconnectWatcher.SetTargetDevice(prefs.AudioDevice);
        _audioDisconnectWatcher.SetEnabled(prefs.PauseOnAudioDisconnect);
        _applyOsdButtonVisibility(prefs);
        _applyIconStyle(prefs.IconStyle);

        _chrome.SetFitWindowToVideo(prefs.FitWindowToVideo);

        bool subPolicyChanged =
            _lastSubsOnByDefault is not null &&
            (_lastSubsOnByDefault != prefs.SubsOnByDefault ||
             !string.Equals(_lastSubLangExceptions, prefs.SubLangExceptions, StringComparison.Ordinal));
        _lastSubsOnByDefault = prefs.SubsOnByDefault;
        _lastSubLangExceptions = prefs.SubLangExceptions;

        if (_engine.IsInitialized)
        {
            MpvSettingsSync.Apply(_engine, prefs, applySubtitlePos: false);
            if (subPolicyChanged)
                _tracks.ApplySubtitlePolicyToCurrent(prefs);
            _osd.UpdateSubtitlePosition();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _store.Changed -= OnPreferencesChanged;
    }
}

