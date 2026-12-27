using Cero.Core.Persistence;
using Cero.Core.Playback;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class ReloadAndAudioTests
{
    [Fact]
    public void AudioDeviceListParser_ParsesValidJsonAndFallsBackSafely()
    {
        string json = """
        [
            {"name":"auto","description":"Autoselect device"},
            {"name":"wasapi/{abc}","description":"Speakers (Realtek)"},
            {"name":"wasapi/{abc}","description":"Duplicate"}
        ]
        """;

        IReadOnlyList<AudioDeviceItem> devices = AudioDeviceListParser.Parse(json);
        Assert.Equal(2, devices.Count);
        Assert.Equal("auto", devices[0].Name);
        Assert.Equal("System default", devices[0].Description);
        Assert.Equal("wasapi/{abc}", devices[1].Name);
        Assert.Equal("Speakers (Realtek)", devices[1].Description);

        IReadOnlyList<AudioDeviceItem> fallback = AudioDeviceListParser.Parse("{broken");
        Assert.Single(fallback);
        Assert.Equal("auto", fallback[0].Name);
    }

    [Fact]
    public void LaunchOptions_RoundTripsReloadFlags()
    {
        string[] built = LaunchOptions.BuildReloadArgs(
            currentPid: 4242,
            filePath: @"C:\Videos\demo.mkv",
            positionSeconds: 123.45,
            isPaused: true,
            openSettingsPage: "Video",
            isAlwaysOnTop: true);

        LaunchOptions parsed = LaunchOptions.Parse(built, fileExists: _ => true);
        Assert.Equal(4242, parsed.WaitForPid);
        Assert.True(parsed.SkipSingleInstance);
        Assert.True(parsed.IsReloaded);
        Assert.True(parsed.ReloadPinned);
        Assert.Equal("Video", parsed.OpenSettingsPage);
        Assert.Equal(123.45, parsed.ReloadPositionSeconds);
        Assert.True(parsed.ReloadPaused);
        Assert.Equal(Path.GetFullPath(@"C:\Videos\demo.mkv"), parsed.FilePath);
    }

    [Fact]
    public void Normalize_ClampsAndTrimsNewAudioFields()
    {
        var raw = new PreferencesModel
        {
            VolumeStepPercent = 7,
            PreferredAudioLanguages = "  jpn,eng  ",
            NormalizeVolume = true,
            AudioPitchCorrection = false,
            AudioDevice = "   "
        };

        PreferencesModel normalized = raw.Normalize();
        Assert.Equal(5, normalized.VolumeStepPercent);
        Assert.Equal(5, (new PreferencesModel { VolumeStepPercent = 3 }).Normalize().VolumeStepPercent);
        Assert.Equal("jpn,eng", normalized.PreferredAudioLanguages);
        Assert.True(normalized.NormalizeVolume);
        Assert.False(normalized.AudioPitchCorrection);
        Assert.Equal("auto", normalized.AudioDevice);
    }
}

