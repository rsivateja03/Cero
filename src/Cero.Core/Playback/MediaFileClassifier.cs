using System.Collections.Frozen;

namespace Cero.Core.Playback;

/// <summary>Pure file-extension classifier backed by <see cref="MediaExtensions"/>.</summary>
public static class MediaFileClassifier
{
    private static readonly FrozenSet<string> VideoSet =
        MediaExtensions.Video.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> SubtitleSet =
        MediaExtensions.Subtitle.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AudioSet =
        MediaExtensions.Audio.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string? path) => HasExtension(path, VideoSet);

    public static bool IsSubtitle(string? path) => HasExtension(path, SubtitleSet);

    public static bool IsAudio(string? path) => HasExtension(path, AudioSet);

    private static bool HasExtension(string? path, FrozenSet<string> extensions)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            string ext = Path.GetExtension(path);
            return !string.IsNullOrEmpty(ext) && extensions.Contains(ext);
        }
        catch (ArgumentException)
        {
            // Malformed paths with invalid characters are simply not supported media files.
            return false;
        }
    }
}

