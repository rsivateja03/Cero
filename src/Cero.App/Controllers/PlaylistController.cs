using Microsoft.UI.Dispatching;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Controllers;

/// <summary>Manages folder playlists, resume positions (5s start / 10s end thresholds), and end-of-playlist policy.</summary>
public sealed class PlaylistController : IDisposable
{
    private const double ResumeMinStartSeconds = 5.0;
    private const double ResumeMinRemainingSeconds = 10.0;

    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly ResumeStore _resumeStore;
    private readonly PreferencesStore _preferencesStore;
    private readonly DispatcherQueue _dispatcher;
    private readonly ToastController _toast;
    private readonly Action _onCloseWindowRequested;
    private readonly Action<string> _onFileOpened;
    private readonly Action _onResetToEmptyState;
    private readonly Action? _onFileSwitching;

    private readonly Lock _stateGate = new();
    private PlaylistState _playlist = PlaylistState.Empty;
    private int _fileGeneration;
    private bool _isWindowActivated;
    private double? _pendingResumeToastSeconds;
    private bool _pendingResumeReady;
    private int _resumePosTicks;
    private bool _disposed;

    public event Action? PlaylistChanged;

    public PlaylistState CurrentPlaylist
    {
        get
        {
            lock (_stateGate)
                return _playlist;
        }
    }

    public PlaylistController(
        IMediaEngine engine,
        PlayerSession session,
        ResumeStore resumeStore,
        PreferencesStore preferencesStore,
        DispatcherQueue dispatcher,
        ToastController toast,
        Action onCloseWindowRequested,
        Action<string> onFileOpened,
        Action onResetToEmptyState,
        Action? onFileSwitching = null)
    {
        _engine = engine;
        _session = session;
        _resumeStore = resumeStore;
        _preferencesStore = preferencesStore;
        _dispatcher = dispatcher;
        _toast = toast;
        _onCloseWindowRequested = onCloseWindowRequested;
        _onFileOpened = onFileOpened;
        _onResetToEmptyState = onResetToEmptyState;
        _onFileSwitching = onFileSwitching;

        _engine.FileEnded += OnEngineFileEnded;
        _engine.FileFailed += OnEngineFileFailed;
        _engine.TimePosChanged += OnEngineTimePosChanged;
    }

    public void NotifyWindowActivated()
    {
        if (_disposed)
            return;

        _isWindowActivated = true;
        TryShowPendingResumeToast();
    }

    public void LoadVideo(string filePath, double? startSecondsOverride = null, bool startPaused = false)
    {
        if (_disposed || !_engine.IsInitialized || string.IsNullOrWhiteSpace(filePath))
            return;

        if (!MediaFileClassifier.IsVideo(filePath))
        {
            _toast.Show("Unsupported file type");
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            AppLog.Warn(nameof(PlaylistController), $"Invalid path '{filePath}'", ex);
            _toast.Show("Invalid file path");
            return;
        }

        SaveCurrentResumePosition();

        IReadOnlyList<string> items = FolderPlaylistScanner.ScanFolder(fullPath);
        PlaylistState nextPlaylist = PlaylistState.FromFolder(items, fullPath);

        lock (_stateGate)
        {
            _playlist = nextPlaylist;
        }

        OpenStateFile(nextPlaylist, fullPath, startSecondsOverride, startPaused);
    }

    public bool LoadFolder(string folderPath)
    {
        if (_disposed || !_engine.IsInitialized || string.IsNullOrWhiteSpace(folderPath))
            return false;

        IReadOnlyList<string> items = FolderPlaylistScanner.ScanDirectory(folderPath);
        if (items.Count == 0)
        {
            _toast.Show("No videos found in folder", icon: AppIconId.Folder);
            return false;
        }

        SaveCurrentResumePosition();
        PlaylistState nextPlaylist = new(items, 0);
        lock (_stateGate)
            _playlist = nextPlaylist;

        OpenStateFile(nextPlaylist, items[0]);
        return true;
    }

    public void PlayAtIndex(int index)
    {
        if (_disposed || !_engine.IsInitialized || !_session.HasMedia)
            return;

        SaveCurrentResumePosition();

        PlaylistState nextState;
        lock (_stateGate)
        {
            if (index < 0 || index >= _playlist.Count || index == _playlist.CurrentIndex)
                return;

            nextState = _playlist.MoveTo(index);
            _playlist = nextState;
        }

        if (nextState.CurrentPath is string target)
            OpenStateFile(nextState, target);
    }

    public void PlayPrevious()
    {
        if (_disposed || !_engine.IsInitialized || !_session.HasMedia)
            return;

        SaveCurrentResumePosition();

        PlaylistStepResult step;
        lock (_stateGate)
        {
            step = _playlist.MovePrevious();
            if (!step.Moved)
                return;

            _playlist = step.State;
        }

        if (step.State.CurrentPath is string target)
            OpenStateFile(step.State, target);
    }

    public void PlayNext(bool isNaturalEof = false)
    {
        if (_disposed || !_engine.IsInitialized || !_session.HasMedia)
            return;

        if (isNaturalEof && _preferencesStore.Current.ResumeLastPosition && _session.CurrentPath is string finishedPath)
            _resumeStore.Remove(finishedPath);
        else if (!isNaturalEof)
            SaveCurrentResumePosition();

        EndOfPlaylistMode endMode = isNaturalEof
            ? _preferencesStore.Current.EndOfPlaylist
            : EndOfPlaylistMode.KeepOpen;

        PlaylistStepResult step;
        lock (_stateGate)
        {
            step = _playlist.MoveNext(endMode);
            if (step.Moved)
                _playlist = step.State;
        }

        if (step.Moved && step.State.CurrentPath is string target)
        {
            OpenStateFile(step.State, target);
            return;
        }

        if (step.ShouldCloseWindow)
        {
            if (isNaturalEof)
                _session.ResetToEmpty();
            _onCloseWindowRequested();
        }
    }

    public void SaveCurrentResumePosition()
    {
        string? path = _session.CurrentPath;
        if (string.IsNullOrWhiteSpace(path) || !_preferencesStore.Current.ResumeLastPosition)
            return;

        double pos = _session.PositionSeconds;
        double duration = _session.DurationSeconds;
        if (!double.IsFinite(pos) || !double.IsFinite(duration) || duration <= 0)
            return;

        if (pos >= ResumeMinStartSeconds && (duration - pos) >= ResumeMinRemainingSeconds)
            _resumeStore.Set(path, pos);
        else if ((duration - pos) < ResumeMinRemainingSeconds)
            _resumeStore.Remove(path);
    }

    private void OpenStateFile(
        PlaylistState state,
        string targetPath,
        double? startSecondsOverride = null,
        bool startPaused = false)
    {
        bool isTransientReload = startSecondsOverride is not null || startPaused;
        double? resumeSeconds = null;
        if (startSecondsOverride is double overridePos && double.IsFinite(overridePos) && overridePos > 0)
        {
            resumeSeconds = overridePos;
        }
        else if (!isTransientReload && _preferencesStore.Current.ResumeLastPosition)
        {
            double? saved = _resumeStore.Get(targetPath);
            if (saved is double s && double.IsFinite(s) && s >= ResumeMinStartSeconds)
                resumeSeconds = s;
        }

        bool wasPlayingMedia = _session.HasMedia;
        lock (_stateGate)
            _fileGeneration++;
        _session.CanPrevious = state.CanPrevious;
        _session.CanNext = state.CanNext;
        _session.ResetForNewFile(targetPath);

        SyncKeepOpen();
        _engine.SetSpeed(1.0);
        _engine.SetSubDelay(0.0);
        _engine.SetAudioDelay(0.0);
        if (startPaused)
        {
            _session.IsPaused = true;
            _engine.SetPaused(true);
        }
        else if (isTransientReload)
        {
            _session.IsPaused = false;
            _engine.SetPaused(false);
        }

        _pendingResumeToastSeconds = (!isTransientReload && resumeSeconds is double r) ? r : null;
        _pendingResumeReady = false;
        _resumePosTicks = 0;

        _toast.Hide();
        if (wasPlayingMedia)
            _onFileSwitching?.Invoke();

        _engine.LoadFile(targetPath, resumeSeconds);

        _onFileOpened(targetPath);
        PlaylistChanged?.Invoke();
    }

    /// <summary>Enables mpv keep-open only on the final playlist item so folders still auto-advance.</summary>
    public void SyncKeepOpen()
    {
        if (!_engine.IsInitialized)
            return;

        bool keepOpen = _preferencesStore.Current.EndOfPlaylist == EndOfPlaylistMode.KeepOpen && !_session.CanNext;
        _engine.SetProperty("keep-open", keepOpen ? "yes" : "no");
    }

    private int CurrentFileGeneration()
    {
        lock (_stateGate)
            return _fileGeneration;
    }

    private void OnEngineFileEnded()
    {
        int generation = CurrentFileGeneration();
        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed && generation == CurrentFileGeneration())
                PlayNext(isNaturalEof: true);
        });
    }

    private void OnEngineFileFailed(string reason)
    {
        int generation = CurrentFileGeneration();
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || generation != CurrentFileGeneration())
                return;

            lock (_stateGate)
                _fileGeneration++;

            ClearPendingResumeToast();
            _session.ResetToEmpty();
            _onResetToEmptyState();
            _toast.Show(reason);
            PlaylistChanged?.Invoke();
        });
    }

    private void OnEngineTimePosChanged(double positionSeconds)
    {
        int generation = CurrentFileGeneration();
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || generation != CurrentFileGeneration() || _pendingResumeToastSeconds is not double target)
                return;

            _resumePosTicks++;
            // Wait until libmpv settles near the resumed timestamp (ignoring a stale initial 0.0)
            // or fall back on the second position update if the seek clamped to duration.
            if (Math.Abs(positionSeconds - target) <= 5.0 || _resumePosTicks >= 2)
            {
                _pendingResumeReady = true;
                TryShowPendingResumeToast();
            }
        });
    }

    private void TryShowPendingResumeToast()
    {
        if (!_isWindowActivated || !_pendingResumeReady || _pendingResumeToastSeconds is not double resumedAt)
            return;

        ClearPendingResumeToast();
        _toast.Show($"Resumed at {TimeFormatter.Format(resumedAt)}");
    }

    private void ClearPendingResumeToast()
    {
        _pendingResumeToastSeconds = null;
        _pendingResumeReady = false;
        _resumePosTicks = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ClearPendingResumeToast();
        _engine.FileEnded -= OnEngineFileEnded;
        _engine.FileFailed -= OnEngineFileFailed;
        _engine.TimePosChanged -= OnEngineTimePosChanged;
    }
}

