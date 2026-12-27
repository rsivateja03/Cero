using System.Globalization;
using System.Text.Json;
using Cero.Core.Diagnostics;

namespace Cero.Core.Playback;

public enum TrackKind
{
    Audio,
    Subtitle,
    Video
}

public readonly record struct TrackItem(
    string Id,
    TrackKind Kind,
    string Label,
    bool IsSelected,
    string? Lang = null,
    string? Title = null,
    string? Codec = null);

/// <summary>Parses libmpv track-list JSON into immutable <see cref="TrackItem"/> snapshots.</summary>
public static class TrackListParser
{
    public static IReadOnlyList<TrackItem> Parse(string? trackListJson, TrackKind kind)
    {
        if (string.IsNullOrWhiteSpace(trackListJson))
            return [];

        string expectedType = kind switch
        {
            TrackKind.Audio => "audio",
            TrackKind.Subtitle => "sub",
            TrackKind.Video => "video",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trackListJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var result = new List<TrackItem>();
            foreach (JsonElement track in doc.RootElement.EnumerateArray())
            {
                if (track.ValueKind != JsonValueKind.Object)
                    continue;

                if (!string.Equals(ReadString(track, "type"), expectedType, StringComparison.OrdinalIgnoreCase))
                    continue;

                int id = ReadInt(track, "id");
                string? lang = ReadString(track, "lang");
                string? title = ReadString(track, "title");
                string? codec = ReadString(track, "codec");
                bool isSelected = ReadBool(track, "selected");

                result.Add(new TrackItem(
                    Id: id.ToString(CultureInfo.InvariantCulture),
                    Kind: kind,
                    Label: BuildLabel(id, lang, title, codec),
                    IsSelected: isSelected,
                    Lang: lang,
                    Title: title,
                    Codec: codec));
            }

            return result;
        }
        catch (JsonException ex)
        {
            AppLog.Error(LogLayer.Core, nameof(TrackListParser), $"Malformed track-list JSON for {kind}", ex);
            return [];
        }
    }

    public static string BuildLabel(int id, string? lang, string? title, string? codec)
    {
        string prefix = !string.IsNullOrWhiteSpace(lang)
            ? lang.Trim().ToUpperInvariant()
            : $"Track {id}";

        if (!string.IsNullOrWhiteSpace(title))
            return $"{prefix} — {title.Trim()}";

        if (!string.IsNullOrWhiteSpace(codec))
            return $"{prefix} ({codec.Trim()})";

        return prefix;
    }

    /// <summary>
    /// Extracts container-header display dimensions (demux-w/h adjusted for demux-par and demux-rotation)
    /// from libmpv track-list JSON so FitWindowToVideo can size immediately without waiting for frame 0 decode.
    /// </summary>
    public static bool TryParseVideoDisplaySize(string? trackListJson, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (string.IsNullOrWhiteSpace(trackListJson))
            return false;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trackListJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return false;

            int fallbackW = 0;
            int fallbackH = 0;

            foreach (JsonElement track in doc.RootElement.EnumerateArray())
            {
                if (track.ValueKind != JsonValueKind.Object)
                    continue;

                if (!string.Equals(ReadString(track, "type"), "video", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (ReadBool(track, "albumart"))
                    continue;

                int rawW = ReadInt(track, "demux-w");
                int rawH = ReadInt(track, "demux-h");
                if (rawW <= 0 || rawH <= 0)
                    continue;

                double par = ReadDouble(track, "demux-par");
                double scaledW = double.IsFinite(par) && par > 0 ? rawW * par : rawW;
                int displayW = (int)Math.Round(scaledW);
                int displayH = rawH;

                int rotation = ReadInt(track, "demux-rotation");
                if (Math.Abs(rotation % 180) == 90)
                    (displayW, displayH) = (displayH, displayW);

                if (displayW <= 0 || displayH <= 0)
                    continue;

                if (ReadBool(track, "selected"))
                {
                    width = displayW;
                    height = displayH;
                    return true;
                }

                if (fallbackW == 0)
                {
                    fallbackW = displayW;
                    fallbackH = displayH;
                }
            }

            if (fallbackW > 0 && fallbackH > 0)
            {
                width = fallbackW;
                height = fallbackH;
                return true;
            }
        }
        catch (JsonException ex)
        {
            AppLog.Error(LogLayer.Core, nameof(TrackListParser), "Malformed track-list JSON while reading video dimensions", ex);
        }

        return false;
    }

    private static double ReadDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out double parsed)
            ? parsed
            : 0.0;

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int parsed)
            ? parsed
            : 0;

    private static bool ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}

/// <summary>Cycles through track snapshots for keyboard shortcuts.</summary>
public static class TrackCycler
{
    public static (string? NextId, string ToastLabel) Next(
        IReadOnlyList<TrackItem> tracks,
        TrackKind kind,
        bool includeOff)
    {
        string emptyLabel = kind switch
        {
            TrackKind.Audio => "No audio tracks",
            TrackKind.Subtitle => "No subtitles",
            _ => "No video tracks"
        };

        if (tracks.Count == 0)
            return (null, emptyLabel);

        string toastPrefix = kind switch
        {
            TrackKind.Audio => "Audio",
            TrackKind.Subtitle => "Sub",
            _ => "Video"
        };

        int currentIndex = -1;
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].IsSelected)
            {
                currentIndex = i;
                break;
            }
        }

        if (includeOff)
        {
            if (currentIndex == -1)
                return (tracks[0].Id, $"{toastPrefix}: {tracks[0].Label}");

            int after = currentIndex + 1;
            if (after >= tracks.Count)
                return ("no", $"{toastPrefix}: Off");

            return (tracks[after].Id, $"{toastPrefix}: {tracks[after].Label}");
        }

        int nextIndex = currentIndex == -1 ? 0 : (currentIndex + 1) % tracks.Count;
        return (tracks[nextIndex].Id, $"{toastPrefix}: {tracks[nextIndex].Label}");
    }
}

