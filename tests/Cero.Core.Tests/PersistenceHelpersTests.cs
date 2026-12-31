using Cero.Core.Persistence;

namespace Cero.Core.Tests;

public sealed class PersistenceHelpersTests : IDisposable
{
    private readonly string _tempDir;

    public PersistenceHelpersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroAtomicTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void AtomicFile_CreatesDirectoryWritesOverwritesAndLeavesNoTempFiles()
    {
        string target = Path.Combine(_tempDir, "nested", "data.json");

        AtomicFile.WriteAllText(target, "{\"v\":1}");
        Assert.Equal("{\"v\":1}", File.ReadAllText(target));

        AtomicFile.WriteAllText(target, "{\"v\":2}");
        Assert.Equal("{\"v\":2}", File.ReadAllText(target));

        string[] leftovers = Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp");
        Assert.Empty(leftovers);
    }

    [Fact]
    public void AtomicFile_RejectsBlankPath()
    {
        Assert.ThrowsAny<ArgumentException>(() => AtomicFile.WriteAllText("", "x"));
        Assert.ThrowsAny<ArgumentException>(() => AtomicFile.WriteAllText("   ", "x"));
    }

    [Fact]
    public void AppPaths_PlacesLogsUnderLogsSubfolder()
    {
        Assert.Equal(Path.Combine(AppPaths.DataFolder, "logs"), AppPaths.LogsDirectory);
        Assert.Equal(Path.Combine(AppPaths.LogsDirectory, "app.log"), AppPaths.LogFile);
        Assert.Equal(Path.Combine(AppPaths.LogsDirectory, "app.prev.log"), AppPaths.PreviousLogFile);
    }

    [Fact]
    public void PreferencesStore_DisposeFlushesPendingWriteWithoutThrowing()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        string backupPath = Path.Combine(_tempDir, "settings.bak.json");

        using (var store = new PreferencesStore(settingsPath, backupPath, TimeSpan.FromSeconds(30)))
        {
            store.Update(p => p with { SeekStepSeconds = 15 });
        }

        using var reloaded = new PreferencesStore(settingsPath, backupPath);
        Assert.Equal(15, reloaded.Current.SeekStepSeconds);
    }
}

