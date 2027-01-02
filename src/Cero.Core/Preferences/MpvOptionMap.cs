namespace Cero.Core.Preferences;

/// <summary>Pure mapping from preference enums to libmpv option strings.</summary>
public static class MpvOptionMap
{
    public static string ToMpvValue(this HrSeekMode mode) => mode switch
    {
        HrSeekMode.Off => "no",
        HrSeekMode.Always => "yes",
        _ => "absolute"
    };

    public static string ToMpvValue(this HwDecodeMode mode) => mode switch
    {
        HwDecodeMode.AutoSafe => "auto-safe",
        HwDecodeMode.D3D11VA => "d3d11va",
        HwDecodeMode.D3D11VACopy => "d3d11va-copy",
        _ => "no"
    };

    public static string ToMpvValue(this DeinterlaceMode mode) => mode switch
    {
        DeinterlaceMode.Auto => "auto",
        DeinterlaceMode.On => "yes",
        _ => "no"
    };

    public static string ToMpvValue(this ToneMapping mode) => mode switch
    {
        ToneMapping.Bt2446a => "bt.2446a",
        ToneMapping.Reinhard => "reinhard",
        ToneMapping.Clip => "clip",
        ToneMapping.Auto => "auto",
        _ => "spline"
    };

    /// <summary>Reports whether <paramref name="mode"/> is supported by the given video output backend.</summary>
    public static bool IsSupportedBy(this ToneMapping mode, VideoOutputMode videoOutput) =>
        videoOutput == VideoOutputMode.GpuNext || mode is ToneMapping.Auto or ToneMapping.Reinhard or ToneMapping.Clip;

    /// <summary>Falls back to <see cref="ToneMapping.Auto"/> when <paramref name="mode"/> is unsupported on <paramref name="videoOutput"/>.</summary>
    public static ToneMapping ResolveFor(this ToneMapping mode, VideoOutputMode videoOutput) =>
        mode.IsSupportedBy(videoOutput) ? mode : ToneMapping.Auto;

    public static string ToMpvValue(this VideoOutputMode mode) => mode switch
    {
        VideoOutputMode.Gpu => "gpu",
        _ => "gpu-next"
    };

    public static string ToMpvValue(this VideoProfileMode mode) => mode switch
    {
        VideoProfileMode.Fast => "fast",
        VideoProfileMode.HighQuality => "high-quality",
        VideoProfileMode.LowLatency => "low-latency",
        _ => "default"
    };

    public static string ToMpvValue(this ScreenshotFormat format) => format switch
    {
        ScreenshotFormat.Jpg => "jpg",
        ScreenshotFormat.Webp => "webp",
        _ => "png"
    };
}

