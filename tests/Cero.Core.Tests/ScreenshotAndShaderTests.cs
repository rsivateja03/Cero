using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class ScreenshotAndShaderTests : IDisposable
{
    private readonly string _tempDir;

    public ScreenshotAndShaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroScreenshotShader_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ScreenshotPathBuilder_FormatsTimestampAndAvoidsCollisions()
    {
        string defaultDir = ScreenshotPathBuilder.GetDefaultDirectory();
        var stamp = new DateTimeOffset(2026, 12, 22, 11, 56, 54, TimeSpan.FromHours(5.5));
        ScreenshotTarget first = ScreenshotPathBuilder.Build(defaultDir, stamp, _ => false);
        Assert.Equal("2026-12-22 115654.png", first.FileName);
        Assert.Equal(@"Pictures\Cero\2026-12-22 115654.png", first.DisplayPath);

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(defaultDir, "2026-12-22 115654.png"),
            Path.Combine(defaultDir, "2026-12-22 115654 (2).png")
        };
        ScreenshotTarget third = ScreenshotPathBuilder.Build(defaultDir, stamp, existing.Contains);
        Assert.Equal("2026-12-22 115654 (3).png", third.FileName);

        ScreenshotTarget jpg = ScreenshotPathBuilder.Build(@"D:\Captures", stamp, _ => false, extension: "jpg");
        Assert.Equal("2026-12-22 115654.jpg", jpg.FileName);
        Assert.Equal(@"Captures\2026-12-22 115654.jpg", jpg.DisplayPath);
    }

    [Fact]
    public void Preferences_ScreenshotDefaultsAndNewOsdButtons()
    {
        var defaults = new PreferencesModel();
        Assert.Equal(ScreenshotFormat.Png, defaults.ScreenshotFormat);
        Assert.Equal(string.Empty, defaults.ScreenshotDirectory);
        Assert.True(defaults.ScreenshotIncludeSubtitles);
        Assert.Equal(90, defaults.ScreenshotQuality);
        Assert.False(defaults.ShowLoopButton);
        Assert.False(defaults.ShowMiniPlayerButton);
        Assert.Equal(ShortcutAction.ToggleLoopFile, defaults.Shortcuts["L"]);

        var clamped = new PreferencesModel
        {
            ScreenshotDirectory = "  D:\\Shots  ",
            ScreenshotQuality = 500
        }.Normalize();
        Assert.Equal(@"D:\Shots", clamped.ScreenshotDirectory);
        Assert.Equal(100, clamped.ScreenshotQuality);

        var clampedLow = new PreferencesModel
        {
            ScreenshotQuality = 1
        }.Normalize();
        Assert.Equal(10, clampedLow.ScreenshotQuality);
    }

    [Fact]
    public void Preferences_NormalizesDefaultShadersAndDelaySteps()
    {
        var prefs = new PreferencesModel
        {
            ShaderPaths = [@"C:\shaders\a.glsl", @"C:\shaders\b.hook", @"C:\shaders\a.glsl"],
            DefaultShaderPaths = [@"C:\shaders\b.hook", @"C:\shaders\missing.glsl", @"C:\shaders\b.hook"],
            AudioDelayStepMs = 999,
            SubDelayStepMs = 50
        }.Normalize();

        Assert.Equal(2, prefs.ShaderPaths.Count);
        Assert.Equal([@"C:\shaders\b.hook"], prefs.DefaultShaderPaths);
        Assert.Equal(100, prefs.AudioDelayStepMs);
        Assert.Equal(50, prefs.SubDelayStepMs);
        Assert.Equal(ShortcutAction.CycleShaders, prefs.Shortcuts["G"]);
    }
}

