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

    [Fact]
    public void AudioDisconnectWatcher_NormalizesAndMatchesWasapiEndpointKeys()
    {
        const string speakersMpv = "wasapi/{ac4459cd-7ff7-46a1-986d-604157994457}";
        const string speakersCore = "{0.0.0.00000000}.{ac4459cd-7ff7-46a1-986d-604157994457}";
        const string headsetCore = "{0.0.0.00000000}.{e970a7b4-14f4-4216-9d60-79c0d96cb021}";
        const string captureCore = "{0.0.1.00000000}.{e970a7b4-14f4-4216-9d60-79c0d96cb021}";

        Assert.Null(AudioDisconnectWatcher.ExtractEndpointKey("auto"));
        Assert.Null(AudioDisconnectWatcher.ExtractEndpointKey(null));
        Assert.Null(AudioDisconnectWatcher.ExtractEndpointKey(captureCore));
        Assert.Equal("{ac4459cd-7ff7-46a1-986d-604157994457}", AudioDisconnectWatcher.ExtractEndpointKey(speakersMpv));
        Assert.True(AudioDisconnectWatcher.EndpointKeysMatch(speakersMpv, speakersCore));
        Assert.False(AudioDisconnectWatcher.EndpointKeysMatch(speakersCore, headsetCore));

        // Pinned device ignores Windows default disconnects and pauses only for the pinned endpoint.
        string? pinnedKey = AudioDisconnectWatcher.ExtractEndpointKey(speakersMpv);
        Assert.False(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            headsetCore, pinnedKey, headsetCore, headsetCore, headsetCore, disconnectedHasSession: true));
        Assert.True(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            speakersCore, pinnedKey, headsetCore, null, null, disconnectedHasSession: false));

        // Auto mode with live session on Speakers ignores BT headset disconnect even if BT was default.
        Assert.False(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            headsetCore, null, headsetCore, speakersCore, speakersCore, disconnectedHasSession: false));
        // Fast WASAPI migration: session already moved to Speakers, but last active output was BT.
        Assert.True(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            headsetCore, null, headsetCore, speakersCore, headsetCore, disconnectedHasSession: false));
        // Capture endpoint disconnect never pauses.
        Assert.False(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            captureCore, null, headsetCore, headsetCore, headsetCore, disconnectedHasSession: true));
        // No session info yet falls back to default render endpoint.
        Assert.True(AudioDisconnectWatcher.ShouldPauseOnDisconnect(
            headsetCore, null, headsetCore, null, null, disconnectedHasSession: false));
    }

    [Fact]
    public void AppIdentity_ScopesSingleInstancePipeToCurrentSession()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.EndsWith($"_{self.SessionId}", AppIdentity.SingleInstancePipeName, StringComparison.Ordinal);
    }
}

