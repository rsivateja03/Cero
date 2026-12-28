using System.Text.Json;
using Cero.Core.Diagnostics;

namespace Cero.Core.Playback;

public readonly record struct ChapterItem(string? Title, double TimeSeconds);

/// <summary>Parses libmpv chapter-list JSON into immutable <see cref="ChapterItem"/> snapshots.</summary>
public static class ChapterListParser
{
    public static IReadOnlyList<ChapterItem> Parse(string? chapterListJson)
    {
        if (string.IsNullOrWhiteSpace(chapterListJson))
            return [];

        try
        {
            using JsonDocument doc = JsonDocument.Parse(chapterListJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var result = new List<ChapterItem>();
            foreach (JsonElement chapter in doc.RootElement.EnumerateArray())
            {
                if (chapter.ValueKind != JsonValueKind.Object)
                    continue;

                string? title = chapter.TryGetProperty("title", out JsonElement titleProp) &&
                                titleProp.ValueKind == JsonValueKind.String
                    ? titleProp.GetString()
                    : null;

                double timeSeconds = 0;
                if (chapter.TryGetProperty("time", out JsonElement timeProp) &&
                    timeProp.ValueKind == JsonValueKind.Number &&
                    timeProp.TryGetDouble(out double parsedTime) &&
                    double.IsFinite(parsedTime) &&
                    parsedTime > 0)
                {
                    timeSeconds = parsedTime;
                }

                result.Add(new ChapterItem(title, timeSeconds));
            }

            return result;
        }
        catch (JsonException ex)
        {
            AppLog.Error(LogLayer.Core, nameof(ChapterListParser), "Malformed chapter-list JSON", ex);
            return [];
        }
    }

    public static string BuildDisplayTitle(ChapterItem chapter, int index = -1) =>
        string.IsNullOrWhiteSpace(chapter.Title)
            ? $"Chapter {(index >= 0 ? index + 1 : 0)}"
            : chapter.Title.Trim();

    public static string BuildLabel(ChapterItem chapter, int index = -1)
    {
        string time = TimeFormatter.Format(chapter.TimeSeconds);
        return $"{BuildDisplayTitle(chapter, index)}  ({time})";
    }

    public static string? FindTitleAt(IReadOnlyList<ChapterItem> chapters, double positionSeconds)
    {
        if (chapters.Count == 0 || !double.IsFinite(positionSeconds) || positionSeconds < 0)
            return null;

        int bestIndex = -1;
        double bestTime = -1;
        const double tolerance = 0.001;

        for (int i = 0; i < chapters.Count; i++)
        {
            double time = chapters[i].TimeSeconds;
            if (!double.IsFinite(time) || time < 0)
                continue;

            if (time <= positionSeconds + tolerance && time >= bestTime)
            {
                bestTime = time;
                bestIndex = i;
            }
        }

        return bestIndex >= 0 ? BuildDisplayTitle(chapters[bestIndex], bestIndex) : null;
    }
}

