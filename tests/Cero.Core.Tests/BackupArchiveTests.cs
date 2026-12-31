using System.IO.Compression;
using Cero.Core.Persistence;

namespace Cero.Core.Tests;

public sealed class BackupArchiveTests : IDisposable
{
    private readonly string _tempDir;

    public BackupArchiveTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroBackupTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ExportInspectAndMergeImport_RoundTripsAssetsAndReportsMissingDeprecated()
    {
        string srcShaders = Path.Combine(_tempDir, "src_shaders");
        string srcFonts = Path.Combine(_tempDir, "src_fonts");
        Directory.CreateDirectory(srcShaders);
        Directory.CreateDirectory(srcFonts);
        File.WriteAllText(Path.Combine(srcShaders, "shared.glsl"), "// new shader");
        File.WriteAllText(Path.Combine(srcFonts, "custom.ttf"), "font-data");

        string archivePath = Path.Combine(_tempDir, "test.backup");
        string json = "{\"SeekStepSeconds\":15,\"ShaderPaths\":[\"C:\\\\old\\\\shared.glsl\"],\"DefaultShaderPaths\":[\"C:\\\\old\\\\shared.glsl\"],\"LegacyField\":true}";
        BackupArchive.Export(archivePath, json, srcShaders, srcFonts, "1.2.1");

        Assert.True(BackupArchive.TryInspect(archivePath, out BackupPreview? preview, out string err), err);
        Assert.NotNull(preview);
        Assert.Equal("1.2.1", preview!.Manifest?.AppVersion);
        Assert.Contains("LegacyField", preview.DeprecatedSettingKeys);
        Assert.NotEmpty(preview.MissingSettingKeys);

        string dstShaders = Path.Combine(_tempDir, "dst_shaders");
        string dstFonts = Path.Combine(_tempDir, "dst_fonts");
        Directory.CreateDirectory(dstShaders);
        Directory.CreateDirectory(dstFonts);
        string keepShader = Path.Combine(dstShaders, "keep.glsl");
        File.WriteAllText(keepShader, "// existing shader");
        File.WriteAllText(Path.Combine(dstShaders, "shared.glsl"), "// old shader");

        string settingsPath = Path.Combine(_tempDir, "settings.json");
        string backupSettingsPath = Path.Combine(_tempDir, "settings.bak.json");
        using var store = new PreferencesStore(settingsPath, backupSettingsPath);
        store.Update(p => p with { ShaderPaths = [keepShader] });

        BackupImportResult result = BackupArchive.ImportMerge(preview, store, dstShaders, dstFonts);
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(1, result.ShadersImported);
        Assert.Equal(1, result.FontsImported);
        Assert.Equal(15, store.Current.SeekStepSeconds);
        // Omitted true-default flags in partial backups must remain true, not flip to default(bool).
        Assert.True(store.Current.KeepOsdOnPause);
        Assert.True(store.Current.SubsOnByDefault);
        Assert.True(store.Current.AudioPitchCorrection);
        Assert.True(File.Exists(keepShader));
        Assert.Equal("// new shader", File.ReadAllText(Path.Combine(dstShaders, "shared.glsl")));
        Assert.Contains(store.Current.ShaderPaths, p => Path.GetFileName(p) == "keep.glsl");
        Assert.Contains(store.Current.ShaderPaths, p => Path.GetFileName(p) == "shared.glsl");
        Assert.Contains(store.Current.DefaultShaderPaths, p => Path.GetFileName(p) == "shared.glsl");
    }

    [Fact]
    public void TryInspect_RejectsZipSlipEntry()
    {
        string archivePath = Path.Combine(_tempDir, "evil.backup");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            using (var sw = new StreamWriter(zip.CreateEntry("settings.json").Open()))
                sw.Write("{}");
            using (var sw = new StreamWriter(zip.CreateEntry("shaders/../evil.glsl").Open()))
                sw.Write("bad");
        }

        Assert.False(BackupArchive.TryInspect(archivePath, out _, out string err));
        Assert.Contains("unsafe", err, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void TryInspect_RejectsUnsupportedFormatVersion(int formatVersion)
    {
        string archivePath = Path.Combine(_tempDir, $"bad-ver-{formatVersion}.backup");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            using (var sw = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                sw.Write($"{{\"FormatVersion\":{formatVersion},\"AppVersion\":\"9.0.0\",\"CreatedUtc\":\"2026-12-28T00:00:00Z\",\"ShaderCount\":0,\"FontCount\":0}}");
            using (var sw = new StreamWriter(zip.CreateEntry("settings.json").Open()))
                sw.Write("{\"SeekStepSeconds\":5}");
        }

        Assert.False(BackupArchive.TryInspect(archivePath, out _, out string err));
        Assert.Contains("format version", err, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryInspect_AcceptsUtf8BomAndRejectsDuplicateKeys()
    {
        string bomArchive = Path.Combine(_tempDir, "bom.backup");
        using (var zip = ZipFile.Open(bomArchive, ZipArchiveMode.Create))
        {
            using (var sw = new StreamWriter(zip.CreateEntry("manifest.json").Open(), new System.Text.UTF8Encoding(true)))
                sw.Write("{\"FormatVersion\":1,\"AppVersion\":\"1.0.0\",\"CreatedUtc\":\"2026-12-28T00:00:00Z\",\"ShaderCount\":0,\"FontCount\":0}");
            using (var sw = new StreamWriter(zip.CreateEntry("settings.json").Open(), new System.Text.UTF8Encoding(true)))
                sw.Write("{\"SeekStepSeconds\":15}");
        }

        Assert.True(BackupArchive.TryInspect(bomArchive, out BackupPreview? preview, out string err), err);
        Assert.NotNull(preview?.Manifest);

        string dupArchive = Path.Combine(_tempDir, "dup.backup");
        using (var zip = ZipFile.Open(dupArchive, ZipArchiveMode.Create))
        {
            using (var sw = new StreamWriter(zip.CreateEntry("settings.json").Open()))
                sw.Write("{\"SeekStepSeconds\":5,\"SeekStepSeconds\":15}");
        }

        Assert.False(BackupArchive.TryInspect(dupArchive, out _, out _));
    }
}

