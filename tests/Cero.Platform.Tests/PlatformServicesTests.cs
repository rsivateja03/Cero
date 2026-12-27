using Cero.Core.Preferences;
using Windows.System;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Platform.Tests;

public sealed class PlatformServicesTests : IDisposable
{
    private readonly string _tempDir;

    public PlatformServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroPlatformTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void NaturalFileSorter_SortsEpisodesInExplorerOrder()
    {
        string[] files = ["ep10.mkv", "ep2.mkv", "ep1.mkv", "ep20.mkv"];
        Array.Sort(files, NaturalFileSorter.Instance);
        Assert.Equal(["ep1.mkv", "ep2.mkv", "ep10.mkv", "ep20.mkv"], files);
    }

    [Fact]
    public void FolderPlaylistScanner_ScansTopLevelVideosNaturally()
    {
        string subDir = Path.Combine(_tempDir, "extras");
        Directory.CreateDirectory(subDir);

        File.WriteAllText(Path.Combine(_tempDir, "ep10.mkv"), "");
        File.WriteAllText(Path.Combine(_tempDir, "ep2.mp4"), "");
        File.WriteAllText(Path.Combine(_tempDir, "notes.txt"), "");
        File.WriteAllText(Path.Combine(_tempDir, "ep2.srt"), "");
        File.WriteAllText(Path.Combine(subDir, "nested.mkv"), "");

        IReadOnlyList<string> results = FolderPlaylistScanner.ScanDirectory(_tempDir);
        Assert.Equal(["ep2.mp4", "ep10.mkv"], results.Select(p => Path.GetFileName(p)).ToArray()!);

        IReadOnlyList<string> fromMissing = FolderPlaylistScanner.ScanDirectory(Path.Combine(_tempDir, "missing"));
        Assert.Empty(fromMissing);
    }

    [Fact]
    public void VirtualKeyMapper_FormatsSpecialKeysAndResolvesChords()
    {
        var helpChord = new ShortcutChord(Ctrl: false, Shift: true, Alt: false, Key: (VirtualKey)191);
        Assert.Equal(["?"], VirtualKeyMapper.FormatChordParts(helpChord));

        var ctrlLeft = new ShortcutChord(Ctrl: true, Shift: false, Alt: false, Key: VirtualKey.Left);
        Assert.Equal("Ctrl+←", VirtualKeyMapper.FormatChord(ctrlLeft));

        var prefs = new PreferencesModel();
        IReadOnlyDictionary<ShortcutChord, ShortcutAction> chords = VirtualKeyMapper.ResolveAllChords(prefs);
        Assert.Equal(prefs.Shortcuts.Count, chords.Count);
        Assert.Equal(ShortcutAction.PlayPause, chords[new ShortcutChord(false, false, false, VirtualKey.Space)]);
    }

    [Fact]
    public void ReloadGate_BuildsUniquePipeNameAndCountsCurrentProcess()
    {
        Assert.Equal($"Cero_Reload_{Environment.ProcessId}", ReloadGate.PipeNameForPid(Environment.ProcessId));
        Assert.True(ReloadGate.CountRunningInstances() >= 1);

        ReloadGate.Register(() => { });
        ReloadGate.Shutdown();
    }

    [Fact]
    public void DisplayServices_SetAwakeLockAndDisposeAreIdempotent()
    {
        using var display = new DisplayServices();
        display.SetAwakeLock(true);
        display.SetAwakeLock(true);
        display.SetAwakeLock(false);
        display.SetAwakeLock(false);
    }
}

