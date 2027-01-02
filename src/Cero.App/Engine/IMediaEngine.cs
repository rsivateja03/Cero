using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.App.Engine;

/// <summary>Abstraction between UI controllers and the underlying libmpv playback engine.</summary>
public interface IMediaEngine : IDisposable
{
    bool IsInitialized { get; }
    VideoOutputMode ActiveVideoOutput => VideoOutputMode.GpuNext;

    IReadOnlyList<TrackItem> AudioTracks { get; }
    IReadOnlyList<TrackItem> SubtitleTracks { get; }
    IReadOnlyList<ChapterItem> Chapters { get; }
    long CurrentChapterIndex { get; }

    event Action<IntPtr>? SwapChainChanged;
    event Action<double>? TimePosChanged;
    event Action<double>? DurationChanged;
    event Action<bool>? PauseChanged;
    event Action<double>? VolumeChanged;
    event Action<bool>? MuteChanged;
    event Action<double>? SpeedChanged;
    event Action<double>? SubDelayChanged;
    event Action<double>? AudioDelayChanged;
    event Action? TracksChanged;
    event Action<long, IReadOnlyList<ChapterItem>>? ChaptersChanged;
    event Action<int, int>? VideoSizeChanged;
    event Action? FileLoaded;
    event Action? FileEnded;
    event Action<string>? FileFailed;
    event Action? PlaybackRestarted;

    void Initialize(
        int physicalWidthPx,
        int physicalHeightPx,
        VideoOutputMode videoOutput = VideoOutputMode.GpuNext,
        VideoProfileMode videoProfile = VideoProfileMode.Default);
    void LoadFile(string path, double? startSeconds = null);
    void Stop();
    void SetPaused(bool paused);
    void Seek(double seconds, string mode);
    void StepFrame(bool forward);
    void AddSubtitle(string path);
    void AddAudio(string path);
    void SetVolume(double volume);
    void SetMute(bool muted);
    void SetSpeed(double speed);
    void SetSubDelay(double seconds);
    void SetAudioDelay(double seconds);
    void SetSubTrack(string trackId);
    void SetAudioTrack(string trackId);
    void SetChapter(long chapterIndex);
    string? TakeScreenshot(string? directory = null, ScreenshotFormat format = ScreenshotFormat.Png, bool includeSubtitles = true);
    void ExecuteRawCommand(string[] args);
    void SetShaders(bool enabled, IReadOnlyList<string> shaderPaths);
    void SetProperty(string name, string value);
    void SetPropertyFlag(string name, bool value);
    void SetPropertyInt64(string name, long value);
    void SetPropertyDouble(string name, double value);
    void SetCompositionSize(int physicalWidthPx, int physicalHeightPx);
    void SetCompositionSizeSync(int physicalWidthPx, int physicalHeightPx);
    IReadOnlyList<AudioDeviceItem> GetAudioDevices();
    MediaStats GetStatsSnapshot();
}

