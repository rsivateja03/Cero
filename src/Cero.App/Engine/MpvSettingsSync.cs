using System.Globalization;
using Cero.Core.Persistence;
using Cero.Core.Preferences;

namespace Cero.App.Engine;

/// <summary>Applies immutable <see cref="Preferences"/> snapshots to an <see cref="IMediaEngine"/>.</summary>
public static class MpvSettingsSync
{
    public static void Apply(IMediaEngine engine, Preferences preferences, bool applySubtitlePos = true)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(preferences);

        if (!engine.IsInitialized)
            return;

        engine.SetProperty("hwdec", preferences.HwDecode.ToMpvValue());
        engine.SetProperty("deinterlace", preferences.Deinterlace.ToMpvValue());
        engine.SetPropertyFlag("target-colorspace-hint", preferences.HdrPassthrough);
        engine.SetProperty("hdr-compute-peak", preferences.HdrComputePeak ? "auto" : "no");
        VideoOutputMode activeVo = engine.ActiveVideoOutput;
        engine.SetProperty("tone-mapping", preferences.ToneMapping.ResolveFor(activeVo).ToMpvValue());
        bool canBlurEdges = activeVo == VideoOutputMode.GpuNext && preferences.BlurVideoEdges;
        engine.SetProperty("border-background", canBlurEdges ? "blur" : "color");
        engine.SetPropertyInt64("background-blur-radius", preferences.EdgeBlurRadius);
        engine.SetProperty("video-sync", preferences.DisplayResample ? "display-resample" : "audio");
        engine.SetProperty("interpolation", preferences.DisplayResample && preferences.Interpolation ? "yes" : "no");
        engine.SetProperty("tscale", preferences.InterpolationFilter switch
        {
            InterpolationFilter.Mitchell => "mitchell",
            InterpolationFilter.Linear => "linear",
            InterpolationFilter.CatmullRom => "catmull_rom",
            InterpolationFilter.Robidoux => "robidoux",
            InterpolationFilter.Gaussian => "gaussian",
            _ => "oversample"
        });
        engine.SetProperty("hr-seek", preferences.HrSeek.ToMpvValue());
        engine.SetProperty("screenshot-format", preferences.ScreenshotFormat.ToMpvValue());
        engine.SetPropertyInt64("screenshot-jpeg-quality", preferences.ScreenshotQuality);
        engine.SetPropertyInt64("screenshot-webp-quality", preferences.ScreenshotQuality);

        engine.SetPropertyInt64("volume-max", preferences.MaxVolume);
        engine.SetProperty("alang", preferences.PreferredAudioLanguages);
        engine.SetProperty("af", preferences.NormalizeVolume ? "lavfi=[dynaudnorm=f=150:g=15:m=10]" : string.Empty);
        engine.SetProperty("audio-pitch-correction", preferences.AudioPitchCorrection ? "yes" : "no");
        engine.SetProperty("audio-device", preferences.AudioDevice);

        if (Directory.Exists(AppPaths.FontsDirectory))
            engine.SetProperty("sub-fonts-dir", AppPaths.FontsDirectory);

        engine.SetProperty("sub-font", preferences.SubFont);
        engine.SetPropertyInt64("sub-font-size", preferences.SubFontSize);
        engine.SetProperty("sub-color", preferences.SubColor);
        engine.SetProperty("sub-border-size", preferences.SubBorderSize.ToString("0.0", CultureInfo.InvariantCulture));
        engine.SetProperty("sub-blur", preferences.SubBlur.ToString("0.0", CultureInfo.InvariantCulture));
        engine.SetProperty("sub-shadow-offset", preferences.SubShadowOffset.ToString("0.0", CultureInfo.InvariantCulture));
        engine.SetPropertyInt64("sub-margin-y", 10);

        if (applySubtitlePos)
            engine.SetPropertyDouble("sub-pos", preferences.SubPos);
    }
}

