using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cero.Core.Preferences;

[JsonConverter(typeof(JsonStringEnumConverter<SeekFeedbackMode>))]
public enum SeekFeedbackMode
{
    [JsonStringEnumMemberName("toast")] Toast,
    [JsonStringEnumMemberName("controls")] Controls
}

[JsonConverter(typeof(HrSeekModeConverter))]
public enum HrSeekMode
{
    Off,
    Absolute,
    Always
}

/// <summary>Maps mpv hr-seek strings ("no", "absolute", "yes") and migrates legacy boolean settings.</summary>
public sealed class HrSeekModeConverter : JsonConverter<HrSeekMode>
{
    public override HrSeekMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True)
            return HrSeekMode.Always;
        if (reader.TokenType == JsonTokenType.False)
            return HrSeekMode.Off;

        if (reader.TokenType == JsonTokenType.String)
        {
            string? value = reader.GetString();
            if (string.Equals(value, "no", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Off", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "keyframes", StringComparison.OrdinalIgnoreCase))
            {
                return HrSeekMode.Off;
            }

            if (string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "always", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
            {
                return HrSeekMode.Always;
            }

            if (string.Equals(value, "absolute", StringComparison.OrdinalIgnoreCase))
                return HrSeekMode.Absolute;
        }

        return HrSeekMode.Absolute;
    }

    public override void Write(Utf8JsonWriter writer, HrSeekMode value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToMpvValue());
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<HwDecodeMode>))]
public enum HwDecodeMode
{
    [JsonStringEnumMemberName("auto-safe")] AutoSafe,
    [JsonStringEnumMemberName("d3d11va")] D3D11VA,
    [JsonStringEnumMemberName("d3d11va-copy")] D3D11VACopy,
    [JsonStringEnumMemberName("no")] Off
}

[JsonConverter(typeof(JsonStringEnumConverter<DeinterlaceMode>))]
public enum DeinterlaceMode
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("yes")] On,
    [JsonStringEnumMemberName("no")] Off
}

[JsonConverter(typeof(JsonStringEnumConverter<ToneMapping>))]
public enum ToneMapping
{
    [JsonStringEnumMemberName("spline")] Spline,
    [JsonStringEnumMemberName("bt.2446a")] Bt2446a,
    [JsonStringEnumMemberName("reinhard")] Reinhard,
    [JsonStringEnumMemberName("clip")] Clip,
    [JsonStringEnumMemberName("auto")] Auto
}

[JsonConverter(typeof(EndOfPlaylistModeConverter))]
public enum EndOfPlaylistMode
{
    CloseWindow,
    KeepOpen,
    RepeatFolder
}

/// <summary>Accepts legacy "idle" values cleanly by mapping them to KeepOpen.</summary>
public sealed class EndOfPlaylistModeConverter : JsonConverter<EndOfPlaylistMode>
{
    public override EndOfPlaylistMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            string? value = reader.GetString();
            if (string.Equals(value, "close-window", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "CloseWindow", StringComparison.OrdinalIgnoreCase))
            {
                return EndOfPlaylistMode.CloseWindow;
            }

            if (string.Equals(value, "keep-open", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "KeepOpen", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "idle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                return EndOfPlaylistMode.KeepOpen;
            }

            if (string.Equals(value, "repeat-folder", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "RepeatFolder", StringComparison.OrdinalIgnoreCase))
            {
                return EndOfPlaylistMode.RepeatFolder;
            }
        }

        return EndOfPlaylistMode.CloseWindow;
    }

    public override void Write(Utf8JsonWriter writer, EndOfPlaylistMode value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            EndOfPlaylistMode.KeepOpen => "keep-open",
            EndOfPlaylistMode.RepeatFolder => "repeat-folder",
            _ => "close-window"
        });
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<VideoOutputMode>))]
public enum VideoOutputMode
{
    [JsonStringEnumMemberName("gpu-next")] GpuNext,
    [JsonStringEnumMemberName("gpu")] Gpu
}

[JsonConverter(typeof(JsonStringEnumConverter<VideoProfileMode>))]
public enum VideoProfileMode
{
    [JsonStringEnumMemberName("default")] Default,
    [JsonStringEnumMemberName("fast")] Fast,
    [JsonStringEnumMemberName("high-quality")] HighQuality,
    [JsonStringEnumMemberName("low-latency")] LowLatency
}

[JsonConverter(typeof(JsonStringEnumConverter<StatsDisplayMode>))]
public enum StatsDisplayMode
{
    [JsonStringEnumMemberName("toggle")] Toggle,
    [JsonStringEnumMemberName("auto-hide")] AutoHide
}

[JsonConverter(typeof(JsonStringEnumConverter<OsdLayoutMode>))]
public enum OsdLayoutMode
{
    [JsonStringEnumMemberName("edge-gradient")] EdgeGradient,
    [JsonStringEnumMemberName("solid-panel")] SolidPanel,
    [JsonStringEnumMemberName("floating-pill")] FloatingPill
}

[JsonConverter(typeof(JsonStringEnumConverter<IconStyleMode>))]
public enum IconStyleMode
{
    [JsonStringEnumMemberName("outlined")] Outlined,
    [JsonStringEnumMemberName("solid")] Solid
}

[JsonConverter(typeof(JsonStringEnumConverter<InterpolationFilter>))]
public enum InterpolationFilter
{
    [JsonStringEnumMemberName("oversample")] Oversample,
    [JsonStringEnumMemberName("mitchell")] Mitchell,
    [JsonStringEnumMemberName("linear")] Linear,
    [JsonStringEnumMemberName("catmull_rom")] CatmullRom,
    [JsonStringEnumMemberName("robidoux")] Robidoux,
    [JsonStringEnumMemberName("gaussian")] Gaussian
}

[JsonConverter(typeof(JsonStringEnumConverter<WheelGestureAction>))]
public enum WheelGestureAction
{
    [JsonStringEnumMemberName("volume")] Volume,
    [JsonStringEnumMemberName("seek")] Seek,
    [JsonStringEnumMemberName("off")] Off
}

[JsonConverter(typeof(JsonStringEnumConverter<ClickGestureAction>))]
public enum ClickGestureAction
{
    [JsonStringEnumMemberName("context-menu")] ContextMenu,
    [JsonStringEnumMemberName("play-pause")] PlayPause,
    [JsonStringEnumMemberName("fullscreen")] Fullscreen,
    [JsonStringEnumMemberName("off")] Off
}

[JsonConverter(typeof(JsonStringEnumConverter<ScreenshotFormat>))]
public enum ScreenshotFormat
{
    [JsonStringEnumMemberName("png")] Png,
    [JsonStringEnumMemberName("jpg")] Jpg,
    [JsonStringEnumMemberName("webp")] Webp
}

