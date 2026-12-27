namespace Cero.Core.Playback;

/// <summary>Canonical supported video and subtitle file extensions (single source of truth).</summary>
public static class MediaExtensions
{
    public static IReadOnlyList<string> Video { get; } =
    [
        ".mkv", ".mp4", ".m4v", ".webm", ".mov", ".avi", ".wmv",
        ".flv", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts"
    ];

    public static IReadOnlyList<string> Subtitle { get; } =
    [
        ".srt", ".ass", ".ssa", ".vtt"
    ];

    public static IReadOnlyList<string> Audio { get; } =
    [
        ".mp3", ".flac", ".aac", ".m4a", ".wav", ".ogg",
        ".opus", ".ac3", ".eac3", ".dts", ".mka", ".wma"
    ];
}

