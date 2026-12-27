using Cero.Core.Diagnostics;

namespace Cero.Core.Tests;

[CollectionDefinition("AppLogSerial", DisableParallelization = true)]
public sealed class AppLogSerialCollection;

[Collection("AppLogSerial")]
public sealed class AppLogTests : IDisposable
{
    private readonly string _tempDir;

    public AppLogTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroLogLayerTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        TestLogInitializer.RedirectAppLogToTemp();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void EnsureLogsDirectory_CreatesConfiguredDirectory()
    {
        AppLog.ConfigureDirectory(_tempDir);
        Assert.False(Directory.Exists(_tempDir));

        AppLog.EnsureLogsDirectory();

        Assert.True(Directory.Exists(_tempDir));
    }

    [Fact]
    public void LayerLogging_SplitsOutputAcrossLayerFiles()
    {
        AppLog.ConfigureDirectory(_tempDir);

        AppLog.Info(LogLayer.App, "AppSrc", "app-entry");
        AppLog.Warn(LogLayer.Core, "CoreSrc", "core-entry");
        AppLog.Warn(LogLayer.Platform, "PlatformSrc", "platform-entry");
        AppLog.Error(LogLayer.Native, "NativeSrc", "native-entry");
        AppLog.Error(LogLayer.Mpv, "vo/gpu-next", "mpv-entry");

        Assert.Contains("app-entry", File.ReadAllText(Path.Combine(_tempDir, "app.log")));
        Assert.Contains("core-entry", File.ReadAllText(Path.Combine(_tempDir, "core.log")));
        Assert.Contains("platform-entry", File.ReadAllText(Path.Combine(_tempDir, "platform.log")));
        Assert.Contains("native-entry", File.ReadAllText(Path.Combine(_tempDir, "native.log")));
        string mpvContent = File.ReadAllText(Path.Combine(_tempDir, "mpv.log"));
        Assert.Contains("[vo/gpu-next] mpv-entry", mpvContent);
        Assert.DoesNotContain("[libmpv]", mpvContent);
    }

    [Fact]
    public void LayerRotation_RotatesEachLayerIndependently()
    {
        AppLog.ConfigureDirectory(_tempDir, maxLogBytes: 120);

        AppLog.Warn(LogLayer.Core, "CoreTest", new string('C', 150));
        AppLog.Warn(LogLayer.Core, "CoreTest", "core-rotated");
        AppLog.Warn(LogLayer.Mpv, "MpvTest", "mpv-small");

        Assert.True(File.Exists(Path.Combine(_tempDir, "core.prev.log")));
        Assert.Contains("core-rotated", File.ReadAllText(Path.Combine(_tempDir, "core.log")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "mpv.prev.log")));
        Assert.Contains("mpv-small", File.ReadAllText(Path.Combine(_tempDir, "mpv.log")));
    }

    [Fact]
    public void Fatal_AcceptsNullExceptionWithoutThrowing()
    {
        AppLog.ConfigureDirectory(_tempDir);

        AppLog.Fatal("AppDomain", (Exception?)null);
        AppLog.Fatal(LogLayer.Core, "CoreFatal", (Exception?)null);

        Assert.Contains("Unhandled fatal error", File.ReadAllText(Path.Combine(_tempDir, "app.log")));
        Assert.Contains("Unhandled fatal error", File.ReadAllText(Path.Combine(_tempDir, "core.log")));
    }
}

