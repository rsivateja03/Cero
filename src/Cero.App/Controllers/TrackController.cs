using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.App.Controllers;

/// <summary>Owns audio/subtitle/chapter buttons, cached flyouts, cycling, delays, and default subtitle selection.</summary>
public sealed class TrackController : IDisposable
{
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly PreferencesStore _preferencesStore;
    private readonly DispatcherQueue _dispatcher;
    private readonly Button _audioButton;
    private readonly Button _subtitleButton;
    private readonly Button _chapterButton;
    private readonly ToastController _toast;
    private readonly Action _onFileLoadedUiRefresh;
    private readonly Lock _audioGate = new();
    private string? _lastAudioTrackId;
    private string? _lastAudioTrackLang;

    private volatile bool _disposed;

    public TrackController(
        IMediaEngine engine,
        PlayerSession session,
        PreferencesStore preferencesStore,
        DispatcherQueue dispatcher,
        Button audioButton,
        Button subtitleButton,
        Button chapterButton,
        ToastController toast,
        Action onFileLoadedUiRefresh)
    {
        _engine = engine;
        _session = session;
        _preferencesStore = preferencesStore;
        _dispatcher = dispatcher;
        _audioButton = audioButton;
        _subtitleButton = subtitleButton;
        _chapterButton = chapterButton;
        _toast = toast;
        _onFileLoadedUiRefresh = onFileLoadedUiRefresh;

        _engine.FileLoaded += OnEngineFileLoaded;
        _engine.TracksChanged += OnEngineTracksChanged;
        _engine.ChaptersChanged += OnEngineChaptersChanged;
    }

    public void PopulateAudioFlyout(MenuFlyout flyout) => PopulateAudioItems(flyout.Items);

    public void PopulateAudioItems(IList<MenuFlyoutItemBase> items)
    {
        TrackFlyoutBuilder.PopulateTracks(items, _session.AudioTracks, includeOff: false, id =>
        {
            _engine.SetAudioTrack(id);
            _session.AudioTracks = MarkSelected(_session.AudioTracks, id);
            UpdateButtonStates();
            _toast.Show($"Audio: Track {id}", icon: AppIconId.Audio);
        });
    }

    public void PopulateSubtitleFlyout(MenuFlyout flyout) => PopulateSubtitleItems(flyout.Items);

    public void PopulateSubtitleItems(IList<MenuFlyoutItemBase> items)
    {
        TrackFlyoutBuilder.PopulateTracks(items, _session.SubtitleTracks, includeOff: true, id =>
        {
            _engine.SetSubTrack(id);
            _session.SubtitleTracks = MarkSelected(_session.SubtitleTracks, id);
            UpdateButtonStates();
            _session.NotifyChanged();
            _toast.Show(id == "no" ? "Subtitles: Off" : $"Subtitles: Track {id}", icon: AppIconId.Subtitles);
        });
    }

    public void PopulateChapterFlyout(MenuFlyout flyout) => PopulateChapterItems(flyout.Items);

    public void PopulateChapterItems(IList<MenuFlyoutItemBase> items)
    {
        TrackFlyoutBuilder.PopulateChapters(items, _session.Chapters, _session.CurrentChapterIndex, index =>
        {
            _engine.SetChapter(index);
            _toast.Show($"Chapter {index + 1}", icon: AppIconId.Chapters);
        });
    }

    public void CycleAudio()
    {
        if (!_session.HasMedia)
            return;

        var (nextId, toastLabel) = TrackCycler.Next(_session.AudioTracks, TrackKind.Audio, includeOff: false);
        if (nextId is not null)
        {
            _engine.SetAudioTrack(nextId);
            _session.AudioTracks = MarkSelected(_session.AudioTracks, nextId);
            UpdateButtonStates();
        }

        _toast.Show(toastLabel, icon: AppIconId.Audio);
    }

    public void CycleSubtitle()
    {
        if (!_session.HasMedia)
            return;

        var (nextId, toastLabel) = TrackCycler.Next(_session.SubtitleTracks, TrackKind.Subtitle, includeOff: true);
        if (nextId is not null)
        {
            _engine.SetSubTrack(nextId);
            _session.SubtitleTracks = MarkSelected(_session.SubtitleTracks, nextId);
            UpdateButtonStates();
            _session.NotifyChanged();
        }

        _toast.Show(toastLabel, icon: AppIconId.Subtitles);
    }

    private static IReadOnlyList<TrackItem> MarkSelected(IReadOnlyList<TrackItem> tracks, string selectedId)
    {
        if (tracks.Count == 0)
            return tracks;

        var updated = new TrackItem[tracks.Count];
        for (int i = 0; i < tracks.Count; i++)
        {
            bool isSelected = string.Equals(tracks[i].Id, selectedId, StringComparison.OrdinalIgnoreCase);
            updated[i] = tracks[i] with { IsSelected = isSelected };
        }

        return updated;
    }

    public void StepChapter(int delta)
    {
        if (!_session.HasMedia)
            return;

        if (_session.Chapters.Count == 0)
        {
            _toast.Show("No chapters", icon: AppIconId.Chapters);
            return;
        }

        long current = _session.CurrentChapterIndex >= 0 ? _session.CurrentChapterIndex : 0;
        long next = Math.Clamp(current + delta, 0, _session.Chapters.Count - 1);
        _engine.SetChapter(next);
        _toast.Show(ChapterListParser.BuildLabel(_session.Chapters[(int)next], (int)next), icon: AppIconId.Chapters);
    }

    public void AdjustSubtitleDelay(double deltaSeconds)
    {
        if (!_session.HasMedia)
            return;

        double next = Math.Round(_session.SubDelaySeconds + deltaSeconds, 3);
        _session.SubDelaySeconds = next;
        _engine.SetSubDelay(next);
        long ms = (long)Math.Round(next * 1000.0);
        _toast.Show($"Sub Delay {(ms >= 0 ? "+" : "")}{ms} ms", icon: AppIconId.Subtitles);
    }

    public void AdjustAudioDelay(double deltaSeconds)
    {
        if (!_session.HasMedia)
            return;

        double next = Math.Round(_session.AudioDelaySeconds + deltaSeconds, 3);
        _session.AudioDelaySeconds = next;
        _engine.SetAudioDelay(next);
        long ms = (long)Math.Round(next * 1000.0);
        _toast.Show($"Audio Delay {(ms >= 0 ? "+" : "")}{ms} ms", icon: AppIconId.Audio);
    }

    public void UpdateButtonStates()
    {
        bool hasMedia = _session.HasMedia;
        _audioButton.IsEnabled = hasMedia && _session.AudioTracks.Count > 0;
        _subtitleButton.IsEnabled = hasMedia && _session.SubtitleTracks.Count > 0;
        _chapterButton.IsEnabled = hasMedia && _session.Chapters.Count > 0;

        string audioTip = "Audio (A)";
        if (hasMedia)
        {
            TrackItem activeAudio = _session.AudioTracks.FirstOrDefault(t => t.IsSelected);
            if (!string.IsNullOrEmpty(activeAudio.Id))
                audioTip = $"Audio: {activeAudio.Label} (A)";
        }
        ToolTipService.SetToolTip(_audioButton, audioTip);

        string subTip = "Subtitles (S)";
        if (hasMedia && _session.SubtitleTracks.Count > 0)
        {
            TrackItem activeSub = _session.SubtitleTracks.FirstOrDefault(t => t.IsSelected);
            subTip = !string.IsNullOrEmpty(activeSub.Id)
                ? $"Subtitles: {activeSub.Label} (S)"
                : "Subtitles: Off (S)";
        }
        ToolTipService.SetToolTip(_subtitleButton, subTip);
    }

    public void ApplySubtitlePolicyToCurrent(Preferences prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        if (_disposed || !_session.HasMedia || !_engine.IsInitialized)
            return;

        ApplySubtitlePolicyCore(prefs);
    }

    private static (string? Id, string? Lang) ResolveActiveAudioTrack(IReadOnlyList<TrackItem> audioTracks)
    {
        foreach (TrackItem track in audioTracks)
        {
            if (track.IsSelected)
                return (track.Id, track.Lang);
        }

        return audioTracks.Count > 0 ? (audioTracks[0].Id, audioTracks[0].Lang) : (null, null);
    }

    private void ApplySubtitlePolicyCore(Preferences prefs)
    {
        var (activeAudioId, activeAudioLang) = ResolveActiveAudioTrack(_engine.AudioTracks);
        lock (_audioGate)
        {
            _lastAudioTrackId = activeAudioId;
            _lastAudioTrackLang = activeAudioLang;
        }

        bool enableSubs = SubtitlePolicy.ShouldEnableSubtitles(
            prefs.SubsOnByDefault,
            prefs.SubLangExceptions,
            activeAudioLang);

        _engine.SetSubTrack(enableSubs ? "auto" : "no");
    }

    private void MaybeReapplySubsForAudioTrackChange()
    {
        var (activeAudioId, activeAudioLang) = ResolveActiveAudioTrack(_engine.AudioTracks);
        string? prevAudioId;
        string? prevAudioLang;
        lock (_audioGate)
        {
            prevAudioId = _lastAudioTrackId;
            prevAudioLang = _lastAudioTrackLang;
            _lastAudioTrackId = activeAudioId;
            _lastAudioTrackLang = activeAudioLang;
        }

        if (prevAudioId is null || activeAudioId is null ||
            string.Equals(prevAudioId, activeAudioId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(prevAudioLang, activeAudioLang, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Preferences prefs = _preferencesStore.Current;
        if (!prefs.UpdateSubsOnAudioChange || string.IsNullOrWhiteSpace(prefs.SubLangExceptions) || !_session.HasMedia)
            return;

        bool enableSubs = SubtitlePolicy.ShouldEnableSubtitles(
            prefs.SubsOnByDefault,
            prefs.SubLangExceptions,
            activeAudioLang);
        _engine.SetSubTrack(enableSubs ? "auto" : "no");
    }

    private void OnEngineFileLoaded()
    {
        if (_disposed)
            return;

        ApplySubtitlePolicyCore(_preferencesStore.Current);

        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            SyncTrackSnapshots();
            SyncChapterSnapshot(_engine.CurrentChapterIndex, _engine.Chapters);
            UpdateButtonStates();
            _session.NotifyChanged();
            _onFileLoadedUiRefresh();
        });
    }

    private void OnEngineTracksChanged()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            SyncTrackSnapshots();
            MaybeReapplySubsForAudioTrackChange();
            UpdateButtonStates();
            _session.NotifyChanged();
        });
    }

    private void OnEngineChaptersChanged(long chapterIndex, IReadOnlyList<ChapterItem> chapters)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            SyncChapterSnapshot(chapterIndex, chapters);
            UpdateButtonStates();
            _session.NotifyChanged();
        });
    }

    private void SyncTrackSnapshots()
    {
        _session.AudioTracks = _engine.AudioTracks;
        _session.SubtitleTracks = _engine.SubtitleTracks;
    }

    private void SyncChapterSnapshot(long index, IReadOnlyList<ChapterItem> chapters)
    {
        _session.Chapters = chapters;
        _session.CurrentChapterIndex = index;

        if (index >= 0 && index < chapters.Count)
        {
            _session.CurrentChapterTitle = ChapterListParser.BuildDisplayTitle(chapters[(int)index], (int)index);
        }
        else
        {
            _session.CurrentChapterTitle = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _engine.FileLoaded -= OnEngineFileLoaded;
        _engine.TracksChanged -= OnEngineTracksChanged;
        _engine.ChaptersChanged -= OnEngineChaptersChanged;
    }
}

