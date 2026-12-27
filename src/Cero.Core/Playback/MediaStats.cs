namespace Cero.Core.Playback;

/// <summary>Immutable snapshot of playback metrics for StatsOverlay plus formatting helpers.</summary>
public sealed record MediaStats
{
    public static MediaStats Empty { get; } = new();

    // File
    public string? FileName { get; init; }
    public string? MediaTitle { get; init; }
    public long? FileSizeBytes { get; init; }
    public string? FileFormat { get; init; }

    // Video
    public string? VideoFormat { get; init; }
    public string? VideoCodec { get; init; }
    public string? VideoProfile { get; init; }
    public string? HwDecCurrent { get; init; }
    public double? ContainerFps { get; init; }
    public double? EstimatedVfFps { get; init; }
    public long? WidthPx { get; init; }
    public long? HeightPx { get; init; }
    public string? ColorMatrix { get; init; }
    public string? Transfer { get; init; }
    public double? VideoBitrateBps { get; init; }

    // Audio
    public string? AudioCodecName { get; init; }
    public string? AudioLang { get; init; }
    public long? AudioChannels { get; init; }
    public long? AudioOutputChannels { get; init; }
    public long? AudioSampleRateHz { get; init; }
    public long? AudioOutputSampleRateHz { get; init; }
    public double? AudioBitrateBps { get; init; }

    // Subtitle
    public string? SubtitleCodec { get; init; }
    public string? SubtitleLang { get; init; }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "—";

        double mib = bytes / (1024.0 * 1024.0);
        return mib >= 1024.0 ? $"{mib / 1024.0:F3} GiB" : $"{mib:F3} MiB";
    }

    public static string FormatBitrate(double bitsPerSecond)
    {
        if (!double.IsFinite(bitsPerSecond) || bitsPerSecond <= 0)
            return "calculating...";

        double kbps = bitsPerSecond / 1000.0;
        return kbps >= 1000.0 ? $"{kbps / 1000.0:F2} Mbps" : $"{kbps:F0} kbps";
    }
}

