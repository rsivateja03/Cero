using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class PreferencesNormalizeTests : IDisposable
{
    private readonly string _tempDir;

    public PreferencesNormalizeTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Normalize_ClampsRangesAndReplacesNonFiniteValues()
    {
        var raw = new PreferencesModel
        {
            SeekStepSeconds = 7,
            MaxVolume = 999,
            DefaultVolume = 200,
            SubFont = "   ",
            SubColor = "",
            SubFontSize = 5,
            SubBorderSize = double.NaN,
            SubPos = 150,
            OsdHideDelaySeconds = double.PositiveInfinity,
            CursorHideDelaySeconds = 99,
            StatsHideDelaySeconds = 1
        };

        PreferencesModel normalized = raw.Normalize();

        Assert.Equal(5, normalized.SeekStepSeconds);
        Assert.Equal(150, normalized.MaxVolume);
        Assert.Equal(150, normalized.DefaultVolume);
        Assert.Equal(PreferencesModel.DefaultSubFont, normalized.SubFont);
        Assert.Equal(PreferencesModel.DefaultSubColor, normalized.SubColor);
        Assert.Equal(20, normalized.SubFontSize);
        Assert.Equal(2.5, normalized.SubBorderSize);
        Assert.Equal(100, normalized.SubPos);
        Assert.Equal(2.5, normalized.OsdHideDelaySeconds);
        Assert.Equal(8.0, normalized.CursorHideDelaySeconds);
        Assert.Equal(3.0, normalized.StatsHideDelaySeconds);
    }

    [Fact]
    public void Normalize_PrunesInvalidKeysAndRestoresDefaultsWhenEmpty()
    {
        var raw = new PreferencesModel
        {
            Shortcuts = new Dictionary<string, ShortcutAction>
            {
                [""] = ShortcutAction.Mute,
                ["bad key!"] = ShortcutAction.Fullscreen
            }
        };

        PreferencesModel normalized = raw.Normalize();
        Assert.Equal(PreferencesModel.DefaultShortcuts().Count, normalized.Shortcuts.Count);
        Assert.Equal(ShortcutKey.Space, normalized.ResolveKey(ShortcutAction.PlayPause));
    }

    [Fact]
    public void Bind_IsImmutableAndReportsDisplacedAction()
    {
        var original = new PreferencesModel();
        var (updated, displaced) = original.Bind(new ShortcutKey("M"), ShortcutAction.Fullscreen);

        Assert.Equal(ShortcutAction.Mute, displaced);
        Assert.Equal(new ShortcutKey("M"), updated.ResolveKey(ShortcutAction.Fullscreen));
        Assert.Null(updated.ResolveKey(ShortcutAction.Mute));

        // Original snapshot remains untouched.
        Assert.Equal(new ShortcutKey("F"), original.ResolveKey(ShortcutAction.Fullscreen));
        Assert.Equal(new ShortcutKey("M"), original.ResolveKey(ShortcutAction.Mute));
    }

    [Fact]
    public void MpvOptionMap_MapsExpectedStrings()
    {
        Assert.Equal("no", HrSeekMode.Off.ToMpvValue());
        Assert.Equal("absolute", HrSeekMode.Absolute.ToMpvValue());
        Assert.Equal("yes", HrSeekMode.Always.ToMpvValue());

        Assert.Equal("auto-safe", HwDecodeMode.AutoSafe.ToMpvValue());
        Assert.Equal("d3d11va", HwDecodeMode.D3D11VA.ToMpvValue());
        Assert.Equal("d3d11va-copy", HwDecodeMode.D3D11VACopy.ToMpvValue());
        Assert.Equal("no", HwDecodeMode.Off.ToMpvValue());

        Assert.Equal("auto", DeinterlaceMode.Auto.ToMpvValue());
        Assert.Equal("yes", DeinterlaceMode.On.ToMpvValue());
        Assert.Equal("no", DeinterlaceMode.Off.ToMpvValue());

        Assert.Equal("spline", ToneMapping.Spline.ToMpvValue());
        Assert.Equal("bt.2446a", ToneMapping.Bt2446a.ToMpvValue());
        Assert.Equal("reinhard", ToneMapping.Reinhard.ToMpvValue());
        Assert.Equal("clip", ToneMapping.Clip.ToMpvValue());
        Assert.Equal("auto", ToneMapping.Auto.ToMpvValue());

        Assert.Equal(ToneMapping.Auto, new PreferencesModel().ToneMapping);
        Assert.Equal(ToneMapping.Auto, (new PreferencesModel { ToneMapping = (ToneMapping)99 }).Normalize().ToneMapping);

        Assert.True(ToneMapping.Spline.IsSupportedBy(VideoOutputMode.GpuNext));
        Assert.True(ToneMapping.Bt2446a.IsSupportedBy(VideoOutputMode.GpuNext));
        Assert.False(ToneMapping.Spline.IsSupportedBy(VideoOutputMode.Gpu));
        Assert.False(ToneMapping.Bt2446a.IsSupportedBy(VideoOutputMode.Gpu));
        Assert.True(ToneMapping.Auto.IsSupportedBy(VideoOutputMode.Gpu));
        Assert.True(ToneMapping.Reinhard.IsSupportedBy(VideoOutputMode.Gpu));
        Assert.True(ToneMapping.Clip.IsSupportedBy(VideoOutputMode.Gpu));

        Assert.Equal(ToneMapping.Spline, ToneMapping.Spline.ResolveFor(VideoOutputMode.GpuNext));
        Assert.Equal(ToneMapping.Bt2446a, ToneMapping.Bt2446a.ResolveFor(VideoOutputMode.GpuNext));
        Assert.Equal(ToneMapping.Auto, ToneMapping.Spline.ResolveFor(VideoOutputMode.Gpu));
        Assert.Equal(ToneMapping.Auto, ToneMapping.Bt2446a.ResolveFor(VideoOutputMode.Gpu));
        Assert.Equal(ToneMapping.Reinhard, ToneMapping.Reinhard.ResolveFor(VideoOutputMode.Gpu));
        Assert.Equal(ToneMapping.Clip, ToneMapping.Clip.ResolveFor(VideoOutputMode.Gpu));

        Assert.Equal("gpu-next", VideoOutputMode.GpuNext.ToMpvValue());
        Assert.Equal("gpu", VideoOutputMode.Gpu.ToMpvValue());
        Assert.Equal("default", VideoProfileMode.Default.ToMpvValue());
        Assert.Equal("fast", VideoProfileMode.Fast.ToMpvValue());
        Assert.Equal("high-quality", VideoProfileMode.HighQuality.ToMpvValue());
        Assert.Equal("low-latency", VideoProfileMode.LowLatency.ToMpvValue());
    }

    [Fact]
    public void PreferencesStore_PersistsFlushAndBacksUpCorruptFile()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        string backupPath = Path.Combine(_tempDir, "settings.bak.json");

        PreferencesModel? observed = null;
        using (var store = new PreferencesStore(settingsPath, backupPath, TimeSpan.FromSeconds(30)))
        {
            store.Changed += snap =>
            {
                // Verify reading Current inside Changed handler does not deadlock (event raised outside lock).
                Assert.Same(snap, store.Current);
                observed = snap;
            };

            store.Update(p => p with
            {
                SeekStepSeconds = 15,
                EndOfPlaylist = EndOfPlaylistMode.RepeatFolder,
                SubFont = "Consolas"
            });

            store.Flush();
        }

        Assert.NotNull(observed);
        Assert.Equal(15, observed!.SeekStepSeconds);

        using (var reloaded = new PreferencesStore(settingsPath, backupPath))
        {
            Assert.Equal(15, reloaded.Current.SeekStepSeconds);
            Assert.Equal(EndOfPlaylistMode.RepeatFolder, reloaded.Current.EndOfPlaylist);
            Assert.Equal("Consolas", reloaded.Current.SubFont);
            Assert.Equal(ShortcutKey.Space, reloaded.Current.ResolveKey(ShortcutAction.PlayPause));
        }

        File.WriteAllText(settingsPath, "{ broken json");
        using (var recovered = new PreferencesStore(settingsPath, backupPath))
        {
            Assert.Equal(5, recovered.Current.SeekStepSeconds);
            Assert.True(File.Exists(backupPath));

            Assert.False(recovered.TryImportJson("{}", out _));
            Assert.False(recovered.TryImportJson("{\"unrelated\": true}", out _));

            string exported = recovered.ExportJson();
            Assert.True(recovered.TryImportJson(exported, out string err), err);

            Assert.True(recovered.TryImportJson("{\"EndOfPlaylist\": \"idle\"}", out string legacyErr), legacyErr);
            Assert.Equal(EndOfPlaylistMode.KeepOpen, recovered.Current.EndOfPlaylist);
        }
    }

    [Fact]
    public void PreferencesStore_TwoInstancesMergeIndependentChanges()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cero-merge-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");
        string backupPath = Path.Combine(tempDir, "settings.bak");
        try
        {
            using var storeA = new PreferencesStore(settingsPath, backupPath);
            using var storeB = new PreferencesStore(settingsPath, backupPath);

            storeA.Update(p => p with { DefaultVolume = 75 });
            storeB.Update(p => p with { OsdLayout = OsdLayoutMode.SolidPanel });

            storeA.Flush();
            storeB.Flush();

            using var verify = new PreferencesStore(settingsPath, backupPath);
            Assert.Equal(75, verify.Current.DefaultVolume);
            Assert.Equal(OsdLayoutMode.SolidPanel, verify.Current.OsdLayout);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PreferencesStore_UpdateDoesNotReplayTransformOnFlushAndWatcherSyncs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cero-watch-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");
        string backupPath = Path.Combine(tempDir, "settings.bak");
        try
        {
            using var storeA = new PreferencesStore(settingsPath, backupPath, enableFileWatcher: true);
            using var storeB = new PreferencesStore(settingsPath, backupPath, enableFileWatcher: true);

            using var synced = new ManualResetEventSlim(false);
            storeB.Changed += p =>
            {
                if (p.IconStyle == IconStyleMode.Solid)
                    synced.Set();
            };

            int calls = 0;
            storeA.Update(p =>
            {
                calls++;
                return p with { IconStyle = IconStyleMode.Solid };
            });

            storeA.Flush();
            Assert.Equal(1, calls);
            Assert.True(synced.Wait(TimeSpan.FromSeconds(3)), "Expected storeB FileSystemWatcher to sync atomic write.");
            Assert.Equal(IconStyleMode.Solid, storeB.Current.IconStyle);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ResumeStore_TwoInstancesMergeIndependentEntries()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cero-resume-merge-{Guid.NewGuid():N}");
        string resumePath = Path.Combine(tempDir, "resume.json");
        string backupPath = Path.Combine(tempDir, "resume.bak");
        try
        {
            using var storeA = new ResumeStore(resumePath, backupPath);
            using var storeB = new ResumeStore(resumePath, backupPath);

            storeA.Set(@"C:\Videos\a.mkv", 42.5);
            storeB.Set(@"C:\Videos\b.mkv", 99.0);

            storeA.Flush();
            storeB.Flush();

            using var verify = new ResumeStore(resumePath, backupPath);
            Assert.Equal(42.5, verify.Get(@"C:\Videos\a.mkv"));
            Assert.Equal(99.0, verify.Get(@"C:\Videos\b.mkv"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Normalize_DefaultsRightClickToContextMenuAndGuardsOtherClicks()
    {
        var defaults = new PreferencesModel();
        Assert.Equal(ClickGestureAction.ContextMenu, defaults.RightClickAction);

        var repaired = (new PreferencesModel
        {
            RightClickAction = (ClickGestureAction)99,
            MiddleClickAction = ClickGestureAction.ContextMenu,
            DoubleClickAction = ClickGestureAction.ContextMenu
        }).Normalize();

        Assert.Equal(ClickGestureAction.ContextMenu, repaired.RightClickAction);
        Assert.Equal(ClickGestureAction.PlayPause, repaired.MiddleClickAction);
        Assert.Equal(ClickGestureAction.Fullscreen, repaired.DoubleClickAction);
    }

    [Fact]
    public void UpdateSubsOnAudioChange_DefaultsOffAndMergesAcrossStores()
    {
        Assert.False(new PreferencesModel().UpdateSubsOnAudioChange);
        Assert.Contains(nameof(PreferencesModel.UpdateSubsOnAudioChange), PreferencesStore.KnownKeys);

        string settingsPath = Path.Combine(_tempDir, "sub-audio-settings.json");
        string backupPath = Path.Combine(_tempDir, "sub-audio-settings.bak");

        using var storeA = new PreferencesStore(settingsPath, backupPath);
        using var storeB = new PreferencesStore(settingsPath, backupPath);

        storeA.Update(p => p with { UpdateSubsOnAudioChange = true });
        storeB.Update(p => p with { SubLangExceptions = "jpn" });

        storeA.Flush();
        storeB.Flush();

        using var verify = new PreferencesStore(settingsPath, backupPath);
        Assert.True(verify.Current.UpdateSubsOnAudioChange);
        Assert.Equal("jpn", verify.Current.SubLangExceptions);
    }

    [Fact]
    public void PartialSettingsJson_PreservesDefaultsForOmittedProperties()
    {
        string settingsPath = Path.Combine(_tempDir, "partial-settings.json");
        string backupPath = Path.Combine(_tempDir, "partial-settings.bak");
        File.WriteAllText(settingsPath, """{"FitWindowToVideo": true, "cursorHideDelaySeconds": 0.75}""");

        using var store = new PreferencesStore(settingsPath, backupPath);
        Assert.True(store.Current.FitWindowToVideo);
        Assert.Equal(0.75, store.Current.CursorHideDelaySeconds, 3);
        Assert.Equal(130, store.Current.MaxVolume);
        Assert.Equal(44, store.Current.SubFontSize);
        Assert.Equal(2.5, store.Current.OsdHideDelaySeconds, 3);
        Assert.True(store.Current.SubsOnByDefault);
        Assert.True(store.Current.KeepOsdOnPause);
        Assert.True(store.Current.ShowCtxClose);
        Assert.Equal(SeekFeedbackMode.Controls, store.Current.SeekFeedback);
        Assert.Equal(HrSeekMode.Absolute, store.Current.HrSeek);
        Assert.Equal(100, store.Current.DefaultVolume);
    }

    [Fact]
    public void HrSeekMode_MigratesLegacyBooleansAndMpvStrings()
    {
        string settingsPath = Path.Combine(_tempDir, "hrseek-settings.json");
        string backupPath = Path.Combine(_tempDir, "hrseek-settings.bak");
        using var store = new PreferencesStore(settingsPath, backupPath);

        Assert.True(store.TryImportJson("""{"HrSeek": true}""", out string err1), err1);
        Assert.Equal(HrSeekMode.Always, store.Current.HrSeek);

        Assert.True(store.TryImportJson("""{"HrSeek": false}""", out string err2), err2);
        Assert.Equal(HrSeekMode.Off, store.Current.HrSeek);

        Assert.True(store.TryImportJson("""{"HrSeek": "absolute"}""", out string err3), err3);
        Assert.Equal(HrSeekMode.Absolute, store.Current.HrSeek);

        Assert.True(store.TryImportJson("""{"HrSeek": "no"}""", out string err4), err4);
        Assert.Equal(HrSeekMode.Off, store.Current.HrSeek);

        Assert.True(store.TryImportJson("""{"HrSeek": "yes"}""", out string err5), err5);
        Assert.Equal(HrSeekMode.Always, store.Current.HrSeek);

        Assert.True(store.TryImportJson("""{"HrSeek": "unknown"}""", out string err6), err6);
        Assert.Equal(HrSeekMode.Absolute, store.Current.HrSeek);
    }

    [Fact]
    public void TrackListParser_TryParseVideoDisplaySize_HandlesParRotationAndAlbumArt()
    {
        const string json = """
            [
              {"type":"video","albumart":true,"selected":false,"demux-w":600,"demux-h":600},
              {"type":"video","albumart":false,"selected":false,"demux-w":1920,"demux-h":804,"demux-par":1.0},
              {"type":"video","albumart":false,"selected":true,"demux-w":1440,"demux-h":1080,"demux-par":1.333333,"demux-rotation":90}
            ]
            """;

        Assert.True(TrackListParser.TryParseVideoDisplaySize(json, out int w, out int h));
        Assert.Equal(1080, w);
        Assert.Equal(1920, h);

        Assert.False(TrackListParser.TryParseVideoDisplaySize("[]", out _, out _));
        Assert.False(TrackListParser.TryParseVideoDisplaySize("{bad", out _, out _));
    }
}

