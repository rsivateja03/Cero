using System.Text.Json;
using System.Text.Json.Serialization;
using Cero.Core.Diagnostics;

namespace Cero.Core.Playback;

public sealed record AudioDeviceItem(string Name, string Description);

internal sealed record RawAudioDeviceEntry(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("description")] string? Description);

[JsonSerializable(typeof(List<RawAudioDeviceEntry>))]
internal partial class AudioDeviceJsonContext : JsonSerializerContext
{
}

/// <summary>Parses mpv's JSON <c>audio-device-list</c> property using AOT-safe source-generated deserialization.</summary>
public static class AudioDeviceListParser
{
    public static IReadOnlyList<AudioDeviceItem> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [new AudioDeviceItem("auto", "System default")];

        try
        {
            List<RawAudioDeviceEntry>? entries = JsonSerializer.Deserialize(json, AudioDeviceJsonContext.Default.ListRawAudioDeviceEntry);
            if (entries is null || entries.Count == 0)
                return [new AudioDeviceItem("auto", "System default")];

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<AudioDeviceItem>(entries.Count);

            foreach (RawAudioDeviceEntry entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Name))
                    continue;

                string name = entry.Name.Trim();
                if (!seen.Add(name))
                    continue;

                string desc = string.Equals(name, "auto", StringComparison.OrdinalIgnoreCase)
                    ? "System default"
                    : string.IsNullOrWhiteSpace(entry.Description)
                        ? name
                        : entry.Description.Trim();

                result.Add(new AudioDeviceItem(name, desc));
            }

            if (!seen.Contains("auto"))
                result.Insert(0, new AudioDeviceItem("auto", "System default"));

            return result;
        }
        catch (JsonException ex)
        {
            AppLog.Warn(LogLayer.Core, nameof(AudioDeviceListParser), "Failed to parse mpv audio-device-list JSON", ex);
            return [new AudioDeviceItem("auto", "System default")];
        }
    }
}

