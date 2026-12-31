using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cero.Core.Diagnostics;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Persistence;

public sealed record BackupManifest(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedUtc,
    int ShaderCount,
    int FontCount);

public sealed record BackupPreview(
    string ArchivePath,
    BackupManifest? Manifest,
    IReadOnlyList<string> ShaderFileNames,
    IReadOnlyList<string> FontFileNames,
    IReadOnlyList<string> MissingSettingKeys,
    IReadOnlyList<string> DeprecatedSettingKeys,
    IReadOnlyList<string> MissingReferencedShaders,
    string SettingsJson);

public sealed record BackupImportResult(
    bool Succeeded,
    string? Error,
    int ShadersImported,
    int FontsImported,
    int MissingSettingsDefaulted,
    int DeprecatedSettingsIgnored);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;

/// <summary>Safe zip-based .backup export, inspection, and merge-import for settings, shortcuts, shaders, and fonts.</summary>
public static class BackupArchive
{
    public const string FileExtension = ".backup";
    public const int CurrentFormatVersion = 1;
    private const string ManifestEntryName = "manifest.json";
    private const string SettingsEntryName = "settings.json";
    private const string ShadersPrefix = "shaders/";
    private const string FontsPrefix = "fonts/";
    private const int MaxEntries = 256;
    private const long MaxSingleFileBytes = 32L * 1024 * 1024;
    private const long MaxTotalBytes = 128L * 1024 * 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void Export(
        string destinationPath,
        string settingsJson,
        string shadersDir,
        string fontsDir,
        string appVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(settingsJson);

        string fullDest = Path.GetFullPath(destinationPath);
        string? parentDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        string[] shaderFiles = CollectTopLevelFiles(shadersDir);
        string[] fontFiles = CollectTopLevelFiles(fontsDir);

        string tempPath = fullDest + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var manifest = new BackupManifest(
                    FormatVersion: CurrentFormatVersion,
                    AppVersion: string.IsNullOrWhiteSpace(appVersion) ? "unknown" : appVersion,
                    CreatedUtc: DateTimeOffset.UtcNow,
                    ShaderCount: shaderFiles.Length,
                    FontCount: fontFiles.Length);

                WriteTextEntry(zip, ManifestEntryName, JsonSerializer.Serialize(manifest, BackupJsonContext.Default.BackupManifest));
                WriteTextEntry(zip, SettingsEntryName, settingsJson);

                foreach (string file in shaderFiles)
                    zip.CreateEntryFromFile(file, ShadersPrefix + Path.GetFileName(file), CompressionLevel.Optimal);

                foreach (string file in fontFiles)
                    zip.CreateEntryFromFile(file, FontsPrefix + Path.GetFileName(file), CompressionLevel.Optimal);
            }

            File.Move(tempPath, fullDest, overwrite: true);
        }
        catch
        {
            TryDeleteTemp(tempPath);
            throw;
        }
    }

    public static bool TryInspect(string archivePath, out BackupPreview? preview, out string error)
    {
        preview = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            error = "Backup file was not found.";
            return false;
        }

        try
        {
            using var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            if (zip.Entries.Count > MaxEntries)
            {
                error = $"Backup contains too many files ({zip.Entries.Count}, limit {MaxEntries}).";
                return false;
            }

            long totalUncompressed = 0;
            ZipArchiveEntry? manifestEntry = null;
            ZipArchiveEntry? settingsEntry = null;
            var shaderNames = new List<string>();
            var fontNames = new List<string>();

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue; // Directory entry

                if (!TryValidateEntryPath(entry.FullName, out string normalizedName))
                {
                    error = $"Backup contains an unsafe entry path: '{entry.FullName}'.";
                    return false;
                }

                if (entry.Length < 0 || entry.Length > MaxSingleFileBytes)
                {
                    error = $"Backup entry '{entry.Name}' exceeds the maximum allowed file size.";
                    return false;
                }

                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxTotalBytes)
                {
                    error = "Backup exceeds the maximum allowed total size.";
                    return false;
                }

                if (string.Equals(normalizedName, ManifestEntryName, StringComparison.OrdinalIgnoreCase))
                    manifestEntry = entry;
                else if (string.Equals(normalizedName, SettingsEntryName, StringComparison.OrdinalIgnoreCase))
                    settingsEntry = entry;
                else if (normalizedName.StartsWith(ShadersPrefix, StringComparison.OrdinalIgnoreCase))
                    shaderNames.Add(Path.GetFileName(normalizedName));
                else if (normalizedName.StartsWith(FontsPrefix, StringComparison.OrdinalIgnoreCase))
                    fontNames.Add(Path.GetFileName(normalizedName));
            }

            if (settingsEntry is null)
            {
                error = "Backup is missing settings.json.";
                return false;
            }

            BackupManifest? manifest = null;
            if (manifestEntry is not null)
            {
                try
                {
                    string manifestJson = ReadEntryTextBounded(manifestEntry, MaxSingleFileBytes);
                    manifest = JsonSerializer.Deserialize(manifestJson, BackupJsonContext.Default.BackupManifest);
                    if (manifest is not null && (manifest.FormatVersion < 1 || manifest.FormatVersion > CurrentFormatVersion))
                    {
                        error = $"Backup format version {manifest.FormatVersion} is not supported (expected 1–{CurrentFormatVersion}).";
                        return false;
                    }
                }
                catch (JsonException ex)
                {
                    AppLog.Warn(LogLayer.Core, nameof(BackupArchive), "Backup manifest.json unreadable; continuing with defaults", ex);
                }
            }

            string settingsJson = ReadEntryTextBounded(settingsEntry, MaxSingleFileBytes);
            using JsonDocument doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "settings.json inside the backup is not a JSON object.";
                return false;
            }

            var presentKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deprecatedKeys = new List<string>();
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                presentKeys.Add(prop.Name);
                if (!PreferencesStore.KnownKeys.Contains(prop.Name))
                    deprecatedKeys.Add(prop.Name);
            }

            var missingKeys = PreferencesStore.KnownKeys
                .Where(k => !presentKeys.Contains(k))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var shaderSet = new HashSet<string>(shaderNames, StringComparer.OrdinalIgnoreCase);
            var missingReferencedShaders = new List<string>();
            PreferencesModel? parsed = PreferencesStore.DeserializeWithLegacyMigration(settingsJson);
            if (parsed?.ShaderPaths is not null)
            {
                foreach (string rawPath in parsed.ShaderPaths)
                {
                    string name = Path.GetFileName(rawPath);
                    if (!string.IsNullOrWhiteSpace(name) && !shaderSet.Contains(name))
                        missingReferencedShaders.Add(name);
                }
            }

            preview = new BackupPreview(
                ArchivePath: archivePath,
                Manifest: manifest,
                ShaderFileNames: shaderNames,
                FontFileNames: fontNames,
                MissingSettingKeys: missingKeys,
                DeprecatedSettingKeys: deprecatedKeys,
                MissingReferencedShaders: missingReferencedShaders,
                SettingsJson: settingsJson);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            error = $"Could not read backup file: {ex.Message}";
            return false;
        }
    }

    public static BackupImportResult ImportMerge(
        BackupPreview preview,
        PreferencesStore store,
        string shadersDir,
        string fontsDir)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            Directory.CreateDirectory(shadersDir);
            Directory.CreateDirectory(fontsDir);

            int shadersImported = 0;
            int fontsImported = 0;
            long totalWritten = 0;

            using (var stream = new FileStream(preview.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;

                    if (!TryValidateEntryPath(entry.FullName, out string normalizedName))
                        return new BackupImportResult(false, $"Unsafe entry path: '{entry.FullName}'.", 0, 0, 0, 0);

                    string? targetDir = null;
                    bool isShader = false;
                    if (normalizedName.StartsWith(ShadersPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        targetDir = shadersDir;
                        isShader = true;
                    }
                    else if (normalizedName.StartsWith(FontsPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        targetDir = fontsDir;
                    }

                    if (targetDir is null)
                        continue;

                    string safeFileName = Path.GetFileName(normalizedName);
                    if (string.IsNullOrWhiteSpace(safeFileName))
                        continue;

                    string fullDest = Path.GetFullPath(Path.Combine(targetDir, safeFileName));
                    string dirPrefix = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!fullDest.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
                        return new BackupImportResult(false, $"Path escaped target directory: '{safeFileName}'.", 0, 0, 0, 0);

                    long written = ExtractEntryBounded(entry, fullDest, MaxSingleFileBytes, MaxTotalBytes - totalWritten);
                    totalWritten += written;
                    if (isShader) shadersImported++;
                    else fontsImported++;
                }
            }

            PreferencesModel? importedRaw = PreferencesStore.DeserializeWithLegacyMigration(preview.SettingsJson);
            if (importedRaw is null)
                return new BackupImportResult(false, "Backup settings.json is empty or invalid.", 0, 0, 0, 0);

            PreferencesModel existing = store.Current;

            // Merge shaders by filename mapped into the local managed shaders folder.
            var mergedShaders = new List<string>(existing.ShaderPaths);
            var existingShaderNames = new HashSet<string>(
                mergedShaders.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n))!,
                StringComparer.OrdinalIgnoreCase);

            foreach (string rawPath in importedRaw.ShaderPaths ?? [])
            {
                string name = Path.GetFileName(rawPath);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                string localPath = Path.Combine(shadersDir, name);
                if (File.Exists(localPath) && existingShaderNames.Add(name))
                    mergedShaders.Add(localPath);
            }

            foreach (string name in preview.ShaderFileNames)
            {
                string localPath = Path.Combine(shadersDir, name);
                if (File.Exists(localPath) && existingShaderNames.Add(name))
                    mergedShaders.Add(localPath);
            }

            var mergedDefaults = new List<string>(existing.DefaultShaderPaths);
            var existingDefaultNames = new HashSet<string>(
                mergedDefaults.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n))!,
                StringComparer.OrdinalIgnoreCase);

            foreach (string rawPath in importedRaw.DefaultShaderPaths ?? [])
            {
                string name = Path.GetFileName(rawPath);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                string localPath = Path.Combine(shadersDir, name);
                if (File.Exists(localPath) && existingDefaultNames.Add(name))
                    mergedDefaults.Add(localPath);
            }

            PreferencesModel merged = importedRaw with
            {
                ShaderPaths = mergedShaders,
                DefaultShaderPaths = mergedDefaults
            };

            store.Update(_ => merged);
            store.Flush();

            return new BackupImportResult(
                Succeeded: true,
                Error: null,
                ShadersImported: shadersImported,
                FontsImported: fontsImported,
                MissingSettingsDefaulted: preview.MissingSettingKeys.Count,
                DeprecatedSettingsIgnored: preview.DeprecatedSettingKeys.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        {
            AppLog.Error(LogLayer.Core, nameof(BackupArchive), "Backup import failed", ex);
            return new BackupImportResult(false, ex.Message, 0, 0, 0, 0);
        }
    }

    private static string[] CollectTopLevelFiles(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return [];

        return Directory.EnumerateFiles(directory, "*.*", SearchOption.TopDirectoryOnly).ToArray();
    }

    private static void WriteTextEntry(ZipArchive zip, string entryName, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using var writer = new StreamWriter(stream, Utf8NoBom);
        writer.Write(content);
    }

    private static string ReadEntryTextBounded(ZipArchiveEntry entry, long maxBytes)
    {
        using Stream input = entry.Open();
        using var output = new MemoryStream();
        byte[] buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Backup entry '{entry.Name}' exceeds maximum allowed size.");

            output.Write(buffer, 0, read);
        }

        byte[] buf = output.GetBuffer();
        int len = (int)output.Length;
        int offset = (len >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) ? 3 : 0;
        return Utf8NoBom.GetString(buf, offset, len - offset);
    }

    private static long ExtractEntryBounded(ZipArchiveEntry entry, string destinationPath, long maxSingleBytes, long remainingTotalBytes)
    {
        if (remainingTotalBytes <= 0)
            throw new InvalidDataException("Backup exceeds total allowed extracted size.");

        string tempPath = destinationPath + $".{Guid.NewGuid():N}.tmp";
        long written = 0;
        try
        {
            using (Stream input = entry.Open())
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    written += read;
                    if (written > maxSingleBytes || written > remainingTotalBytes)
                        throw new InvalidDataException($"Entry '{entry.Name}' exceeds extraction size limit.");

                    output.Write(buffer, 0, read);
                }
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            return written;
        }
        catch
        {
            TryDeleteTemp(tempPath);
            throw;
        }
    }

    private static bool TryValidateEntryPath(string rawName, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawName))
            return false;

        string slash = rawName.Replace('\\', '/').Trim();
        if (slash.StartsWith('/') || slash.Contains(':') || slash.Contains('\0'))
            return false;

        string[] segments = slash.Split('/');
        if (segments.Any(s => s is "" or "." or ".."))
            return false;

        normalized = string.Join('/', segments);
        if (string.Equals(normalized, ManifestEntryName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, SettingsEntryName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return segments.Length == 2 &&
               (string.Equals(segments[0], "shaders", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(segments[0], "fonts", StringComparison.OrdinalIgnoreCase));
    }

    private static void TryDeleteTemp(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Ignore cleanup failure for temp file.
        }
    }
}

