using Cero.Core.Playback;

namespace Cero.App.State;

/// <summary>Single UI-thread source of truth for active playback state.</summary>
public sealed class PlayerSession
{
    public bool HasMedia { get; set; }
    public string? CurrentPath { get; set; }
    public bool IsPaused { get; set; } = true;
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public double Volume { get; set; } = 100.0;
    public bool IsMuted { get; set; }
    public double Speed { get; set; } = 1.0;
    public double SubDelaySeconds { get; set; }
    public double AudioDelaySeconds { get; set; }
    public long CurrentChapterIndex { get; set; } = -1;
    public string? CurrentChapterTitle { get; set; }
    public IReadOnlyList<TrackItem> AudioTracks { get; set; } = [];
    public IReadOnlyList<TrackItem> SubtitleTracks { get; set; } = [];
    public IReadOnlyList<ChapterItem> Chapters { get; set; } = [];
    public bool CanPrevious { get; set; }
    public bool CanNext { get; set; }
    public bool IsFullscreen { get; set; }
    public bool IsCompactOverlay { get; set; }
    public bool IsLoopingFile { get; set; }
    public bool IsScrubbing { get; set; }
    public bool IsScrubPaused { get; set; }

    public event Action? StateChanged;

    public void NotifyChanged() => StateChanged?.Invoke();

    public void ResetForNewFile(string path)
    {
        HasMedia = true;
        CurrentPath = path;
        PositionSeconds = 0;
        DurationSeconds = 0;
        Speed = 1.0;
        SubDelaySeconds = 0;
        AudioDelaySeconds = 0;
        CurrentChapterIndex = -1;
        CurrentChapterTitle = null;
        AudioTracks = [];
        SubtitleTracks = [];
        Chapters = [];
        IsScrubbing = false;
        IsScrubPaused = false;
        NotifyChanged();
    }

    public void ResetToEmpty()
    {
        HasMedia = false;
        CurrentPath = null;
        IsPaused = true;
        PositionSeconds = 0;
        DurationSeconds = 0;
        Speed = 1.0;
        SubDelaySeconds = 0;
        AudioDelaySeconds = 0;
        CurrentChapterIndex = -1;
        CurrentChapterTitle = null;
        AudioTracks = [];
        SubtitleTracks = [];
        Chapters = [];
        CanPrevious = false;
        CanNext = false;
        IsLoopingFile = false;
        IsScrubbing = false;
        IsScrubPaused = false;
        NotifyChanged();
    }
}

