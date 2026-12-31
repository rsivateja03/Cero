using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cero.Core.Diagnostics;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Persistence;

/// <summary>Thread-safe immutable snapshot store with cross-process field-level merge, debounced atomic writes, and optional live sync.</summary>
public sealed class PreferencesStore : IDisposable
{
    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan WatcherDebounceDelay = TimeSpan.FromMilliseconds(150);

    public static IReadOnlySet<string> KnownKeys => KnownPreferenceKeys.Value;

    // Derived lazily from the source-generated Preferences JSON schema so startup skips JsonNode allocation.
    private static readonly Lazy<HashSet<string>> KnownPreferenceKeys = new(BuildKnownKeys);

    private static HashSet<string> BuildKnownKeys()
    {
        var defaultsNode = JsonSerializer.SerializeToNode(new PreferencesModel(), PreferencesJsonContext.Default.Preferences) as JsonObject;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (defaultsNode is not null)
        {
            foreach (var (key, _) in defaultsNode)
                keys.Add(key);
        }

        return keys;
    }

    private readonly string _filePath;
    private readonly string _backupFilePath;
    private readonly TimeSpan _debounceDelay;
    private readonly Lock _gate = new();
    private readonly Lock _ioGate = new();
    private readonly Timer _debounceTimer;
    private readonly Timer? _reloadTimer;
    private readonly FileSystemWatcher? _watcher;

    private PreferencesModel _current;
    private PreferencesModel? _pendingBaseline;
    private string? _lastKnownJson;
    private long _snapshotVersion;
    private long _lastWrittenVersion;
    private int _consecutiveFlushFailures;
    private bool _replaceAllPending;
    private bool _hasPendingWrite;
    private bool _disposed;

    /// <summary>Raised outside internal locks after every local update or external cross-process reload.</summary>
    public event Action<PreferencesModel>? Changed;

    public PreferencesStore(
        string? filePath = null,
        string? backupFilePath = null,
        TimeSpan? debounceDelay = null,
        bool enableFileWatcher = false)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.SettingsFile : filePath;
        _backupFilePath = string.IsNullOrWhiteSpace(backupFilePath) ? AppPaths.SettingsBackupFile : backupFilePath;
        _debounceDelay = debounceDelay ?? DefaultDebounceDelay;
        _debounceTimer = new Timer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _current = Load(out _lastKnownJson);

        if (enableFileWatcher)
        {
            _reloadTimer = new Timer(_ => ReloadFromDisk(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _watcher = TryCreateWatcher();
        }
    }

    public PreferencesModel Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public PreferencesModel Update(Func<PreferencesModel, PreferencesModel> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        return ApplyUpdate(transform, replaceAll: false);
    }

    /// <summary>Exports all settings and keyboard shortcuts as a single JSON document.</summary>
    public string ExportJson()
    {
        PreferencesModel snapshot = Current;
        return JsonSerializer.Serialize(snapshot, PreferencesJsonContext.Default.Preferences);
    }

    /// <summary>Validates and imports a combined Cero settings + shortcuts JSON file.</summary>
    public bool TryImportJson(string json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "The selected JSON file is empty.";
            return false;
        }

        try
        {
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    error = "Invalid settings file: expected a JSON object.";
                    return false;
                }

                bool hasRecognizedKey = false;
                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (KnownPreferenceKeys.Value.Contains(prop.Name))
                    {
                        hasRecognizedKey = true;
                        break;
                    }
                }

                if (!hasRecognizedKey)
                {
                    error = "This JSON file does not contain Cero settings.";
                    return false;
                }
            }

            PreferencesModel loaded = DeserializeWithLegacyMigration(json)
                ?? throw new JsonException("Deserialized preferences object was null.");
            PreferencesModel normalized = loaded.Normalize();
            ApplyUpdate(_ => normalized, replaceAll: true);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            AppLog.Error(LogLayer.Core, nameof(PreferencesStore), "Settings import failed", ex);
            error = "Invalid JSON format.";
            return false;
        }
    }

    public void Flush()
    {
        PreferencesModel? mergedNotification = null;
        lock (_ioGate)
        {
            PreferencesModel? baseline;
            PreferencesModel target;
            bool replaceAll;
            long version;

            lock (_gate)
            {
                if (!_hasPendingWrite)
                    return;

                _hasPendingWrite = false;
                version = ++_snapshotVersion;
                replaceAll = _replaceAllPending;
                _replaceAllPending = false;
                baseline = _pendingBaseline;
                _pendingBaseline = null;
                target = _current;
                if (!_disposed)
                    _debounceTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }

            if (version <= _lastWrittenVersion)
                return;

            try
            {
                PreferencesModel toWrite = CrossProcessFileLock.Run(_filePath, () =>
                {
                    PreferencesModel merged;
                    if (replaceAll || baseline is null)
                    {
                        merged = target;
                    }
                    else
                    {
                        PreferencesModel diskBase = LoadFromDiskUnlocked(out _);
                        merged = MergeChangedFields(diskBase, baseline, target).Normalize();
                    }

                    string json = JsonSerializer.Serialize(merged, PreferencesJsonContext.Default.Preferences);
                    CrossProcessFileLock.WriteAllTextWithRetry(_filePath, json);
                    lock (_gate)
                    {
                        _lastKnownJson = json;
                    }

                    return merged;
                });

                _lastWrittenVersion = version;

                lock (_gate)
                {
                    _consecutiveFlushFailures = 0;
                    if (!_hasPendingWrite && !_disposed)
                    {
                        _current = toWrite;
                        mergedNotification = toWrite;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error(LogLayer.Core, nameof(PreferencesStore), "Settings save failed; keeping changes pending", ex);
                lock (_gate)
                {
                    _hasPendingWrite = true;
                    if (replaceAll)
                    {
                        _replaceAllPending = true;
                        _pendingBaseline = null;
                    }
                    else if (!_replaceAllPending && baseline is not null)
                    {
                        // Restore the earlier baseline so fields from the failed flush remain in the diff against any racing Update().
                        _pendingBaseline = baseline;
                    }

                    _consecutiveFlushFailures++;
                    if (!_disposed && _consecutiveFlushFailures <= 3)
                    {
                        TimeSpan backoff = TimeSpan.FromSeconds(1 << (_consecutiveFlushFailures - 1));
                        _debounceTimer.Change(backoff, Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }

        if (mergedNotification is not null)
            Changed?.Invoke(mergedNotification);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _debounceTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _reloadTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnWatcherEvent;
            _watcher.Created -= OnWatcherEvent;
            _watcher.Renamed -= OnWatcherRenamed;
            _watcher.Error -= OnWatcherError;
            _watcher.Dispose();
        }

        if (_reloadTimer is not null)
        {
            using var reloadWait = new ManualResetEvent(false);
            if (_reloadTimer.Dispose(reloadWait))
                reloadWait.WaitOne(TimeSpan.FromSeconds(2));
        }

        using (var flushWait = new ManualResetEvent(false))
        {
            if (_debounceTimer.Dispose(flushWait))
                flushWait.WaitOne(TimeSpan.FromSeconds(2));
        }

        Flush();
    }

    private PreferencesModel ApplyUpdate(Func<PreferencesModel, PreferencesModel> transform, bool replaceAll)
    {
        PreferencesModel next;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Evaluate the transform synchronously on the caller's thread so UI-bound lambdas never run on the timer thread.
            PreferencesModel prev = _current;
            next = (transform(prev) ?? new PreferencesModel()).Normalize();
            _current = next;

            if (replaceAll)
            {
                _pendingBaseline = null;
                _replaceAllPending = true;
            }
            else if (!_replaceAllPending && _pendingBaseline is null)
            {
                _pendingBaseline = prev;
            }

            _hasPendingWrite = true;
            _consecutiveFlushFailures = 0;
            _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
        }

        Changed?.Invoke(next);
        return next;
    }

    private static PreferencesModel MergeChangedFields(
        PreferencesModel diskBase,
        PreferencesModel baseline,
        PreferencesModel target)
    {
        var diskObj = JsonSerializer.SerializeToNode(diskBase, PreferencesJsonContext.Default.Preferences) as JsonObject;
        var baselineObj = JsonSerializer.SerializeToNode(baseline, PreferencesJsonContext.Default.Preferences) as JsonObject;
        var targetObj = JsonSerializer.SerializeToNode(target, PreferencesJsonContext.Default.Preferences) as JsonObject;

        if (diskObj is null || baselineObj is null || targetObj is null)
            return target;

        foreach (var (key, targetValue) in targetObj)
        {
            baselineObj.TryGetPropertyValue(key, out JsonNode? baselineValue);
            if (!JsonNode.DeepEquals(targetValue, baselineValue))
                diskObj[key] = targetValue?.DeepClone();
        }

        return JsonSerializer.Deserialize(diskObj, PreferencesJsonContext.Default.Preferences) ?? target;
    }

    private void ReloadFromDisk()
    {
        lock (_gate)
        {
            if (_disposed || _hasPendingWrite)
                return;
        }

        PreferencesModel? reloaded = null;
        lock (_ioGate)
        {
            try
            {
                CrossProcessFileLock.Run(_filePath, () =>
                {
                    string? raw = CrossProcessFileLock.ReadAllTextWithRetry(_filePath);
                    if (string.IsNullOrWhiteSpace(raw))
                        return 0;

                    lock (_gate)
                    {
                        if (_disposed || _hasPendingWrite || string.Equals(raw, _lastKnownJson, StringComparison.Ordinal))
                            return 0;
                    }

                    PreferencesModel parsed = (DeserializeWithLegacyMigration(raw)
                                              ?? new PreferencesModel()).Normalize();

                    lock (_gate)
                    {
                        if (_disposed || _hasPendingWrite)
                            return 0;

                        _lastKnownJson = raw;
                        _current = parsed;
                        reloaded = parsed;
                    }

                    return 0;
                });
            }
            catch (Exception ex)
            {
                AppLog.Warn(LogLayer.Core, nameof(PreferencesStore), "Failed to reload settings updated by another instance", ex);
            }
        }

        if (reloaded is not null)
            Changed?.Invoke(reloaded);
    }

    private FileSystemWatcher? TryCreateWatcher()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (string.IsNullOrEmpty(dir))
                return null;

            Directory.CreateDirectory(dir);
            // Use wildcard filter so atomic temp-file renames (settings.json.<pid>.<guid>.tmp -> settings.json) are never dropped on Windows.
            var watcher = new FileSystemWatcher(dir)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };
            watcher.Changed += OnWatcherEvent;
            watcher.Created += OnWatcherEvent;
            watcher.Renamed += OnWatcherRenamed;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Core, nameof(PreferencesStore), "Could not start settings FileSystemWatcher; live cross-instance sync disabled", ex);
            return null;
        }
    }

    private void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        if (IsTargetFile(e.FullPath))
            ScheduleReload();
    }

    private void OnWatcherRenamed(object sender, RenamedEventArgs e)
    {
        if (IsTargetFile(e.FullPath))
            ScheduleReload();
    }

    private bool IsTargetFile(string fullPath) =>
        string.Equals(Path.GetFileName(fullPath), Path.GetFileName(_filePath), StringComparison.OrdinalIgnoreCase);

    private void OnWatcherError(object sender, ErrorEventArgs e) =>
        AppLog.Warn(LogLayer.Core, nameof(PreferencesStore), "Settings FileSystemWatcher error", e.GetException());

    private void ScheduleReload()
    {
        lock (_gate)
        {
            if (!_disposed && _reloadTimer is not null)
                _reloadTimer.Change(WatcherDebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private PreferencesModel Load(out string? rawJson)
    {
        try
        {
            var (model, json) = CrossProcessFileLock.Run(_filePath, () =>
            {
                PreferencesModel loaded = LoadFromDiskUnlocked(out string? text);
                return (loaded, text);
            });
            rawJson = json;
            return model;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(LogLayer.Core, nameof(PreferencesStore), "Settings file temporarily locked at startup; using defaults in memory", ex);
            rawJson = null;
            return new PreferencesModel().Normalize();
        }
    }

    private PreferencesModel LoadFromDiskUnlocked(out string? rawJson)
    {
        rawJson = null;
        if (!File.Exists(_filePath))
            return new PreferencesModel().Normalize();

        // Let transient IOException / UnauthorizedAccessException propagate so Flush() never overwrites settings.json with defaults.
        rawJson = CrossProcessFileLock.ReadAllTextWithRetry(_filePath);
        if (string.IsNullOrWhiteSpace(rawJson))
            return new PreferencesModel().Normalize();

        try
        {
            PreferencesModel loaded = DeserializeWithLegacyMigration(rawJson)
                                      ?? new PreferencesModel();
            return loaded.Normalize();
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            AppLog.Warn(LogLayer.Core, nameof(PreferencesStore), "Settings file unreadable, backing up and using defaults", ex);
            BackupCorruptFile();
            rawJson = null;
            return new PreferencesModel().Normalize();
        }
    }

    internal static PreferencesModel? DeserializeWithLegacyMigration(string json)
    {
        // Preferences has >64 properties, so System.Text.Json's LargeObjectWithParameterizedConstructorConverter
        // passes default(T) (0/false) for omitted properties instead of keeping init defaults. Overlay partial
        // or non-PascalCase JSON onto serialized defaults.
        if (JsonNode.Parse(json) is JsonObject incoming)
        {
            HashSet<string> known = KnownPreferenceKeys.Value;
            if (!ContainsAllKeysExact(incoming, known))
            {
                if (JsonSerializer.SerializeToNode(new PreferencesModel(), PreferencesJsonContext.Default.Preferences) is JsonObject merged)
                {
                    bool hasShortcutsVersion = false;
                    foreach (var (key, value) in incoming)
                    {
                        if (string.Equals(key, nameof(PreferencesModel.ShortcutsVersion), StringComparison.OrdinalIgnoreCase))
                            hasShortcutsVersion = true;

                        string? canonicalKey = FindKeyCaseInsensitive(merged, key);
                        merged[canonicalKey ?? key] = value?.DeepClone();
                    }

                    if (!hasShortcutsVersion)
                        merged[nameof(PreferencesModel.ShortcutsVersion)] = 0;

                    return merged.Deserialize(PreferencesJsonContext.Default.Preferences);
                }
            }
        }

        return JsonSerializer.Deserialize(json, PreferencesJsonContext.Default.Preferences);
    }

    private static bool ContainsAllKeysExact(JsonObject obj, HashSet<string> requiredKeys)
    {
        if (obj.Count < requiredKeys.Count)
            return false;

        foreach (string required in requiredKeys)
        {
            if (!obj.ContainsKey(required))
                return false;
        }

        return true;
    }

    private static string? FindKeyCaseInsensitive(JsonObject obj, string target)
    {
        foreach (var (key, _) in obj)
        {
            if (string.Equals(key, target, StringComparison.OrdinalIgnoreCase))
                return key;
        }

        return null;
    }

    private void BackupCorruptFile()
    {
        try
        {
            if (!File.Exists(_filePath))
                return;

            string? dir = Path.GetDirectoryName(_backupFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.Copy(_filePath, _backupFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Error(LogLayer.Core, nameof(PreferencesStore), "Could not back up corrupt settings file", ex);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PreferencesModel))]
internal partial class PreferencesJsonContext : JsonSerializerContext
{
}
