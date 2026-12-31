using System.Text.Json;
using System.Text.Json.Serialization;
using Cero.Core.Diagnostics;

namespace Cero.Core.Persistence;

public sealed record ResumeEntry(double PositionSeconds, DateTimeOffset LastPlayedUtc);

/// <summary>Thread-safe resume position store with true LRU eviction, cross-process merge locking, and debounced atomic writes.</summary>
public sealed class ResumeStore : IDisposable
{
    public const int DefaultMaxEntries = 500;
    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);

    private readonly string _filePath;
    private readonly string _backupFilePath;
    private readonly int _maxEntries;
    private readonly TimeSpan _debounceDelay;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private readonly Lock _ioGate = new();
    private readonly Timer _debounceTimer;

    private readonly Dictionary<string, ResumeEntry?> _pendingChanges = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ResumeEntry>? _cache;
    private bool _loadedFromDisk;
    private bool _pendingClear;
    private bool _clearInFlight;
    private int _clearGeneration;
    private int _consecutiveFlushFailures;
    private long _snapshotVersion;
    private long _lastWrittenVersion;
    private bool _hasPendingWrite;
    private bool _disposed;

    public ResumeStore(
        string? filePath = null,
        string? backupFilePath = null,
        TimeSpan? debounceDelay = null,
        int maxEntries = DefaultMaxEntries,
        TimeProvider? timeProvider = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.ResumeFile : filePath;
        _backupFilePath = string.IsNullOrWhiteSpace(backupFilePath) ? AppPaths.ResumeBackupFile : backupFilePath;
        _debounceDelay = debounceDelay ?? DefaultDebounceDelay;
        _maxEntries = Math.Max(1, maxEntries);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _debounceTimer = new Timer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public double? Get(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        lock (_gate)
        {
            EnsureLoaded();
            return _cache!.TryGetValue(filePath, out ResumeEntry? entry) ? entry.PositionSeconds : null;
        }
    }

    public void Set(string filePath, double positionSeconds)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !double.IsFinite(positionSeconds) || positionSeconds < 0)
            return;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureLoaded();

            var entry = new ResumeEntry(positionSeconds, _timeProvider.GetUtcNow());
            _cache![filePath] = entry;
            _pendingChanges[filePath] = entry;
            EnforceCap(_cache);
            ScheduleSave();
        }
    }

    public void Remove(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureLoaded();

            if (_cache!.Remove(filePath) || !_loadedFromDisk)
            {
                _pendingChanges[filePath] = null;
                ScheduleSave();
            }
        }
    }

    public int Clear()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureLoaded();

            int removed = _cache!.Count;
            _cache.Clear();
            _pendingChanges.Clear();
            _pendingClear = true;
            _clearGeneration++;
            ScheduleSave();
            return removed;
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _cache!.Count;
            }
        }
    }

    public void Flush()
    {
        lock (_ioGate)
        {
            Dictionary<string, ResumeEntry?> changes;
            bool clearFirst;
            int clearGen;
            long version;

            lock (_gate)
            {
                if (!_hasPendingWrite || _cache is null)
                    return;

                _hasPendingWrite = false;
                version = ++_snapshotVersion;
                clearFirst = _pendingClear;
                clearGen = _clearGeneration;
                _pendingClear = false;
                _clearInFlight = clearFirst;
                changes = new Dictionary<string, ResumeEntry?>(_pendingChanges, StringComparer.OrdinalIgnoreCase);
                _pendingChanges.Clear();
                if (!_disposed)
                    _debounceTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }

            if (version <= _lastWrittenVersion)
                return;

            try
            {
                Dictionary<string, ResumeEntry> flushed = CrossProcessFileLock.Run(_filePath, () =>
                {
                    var merged = clearFirst
                        ? new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase)
                        : LoadFromDiskUnlocked();

                    foreach (var (key, entry) in changes)
                    {
                        if (entry is null)
                        {
                            merged.Remove(key);
                        }
                        else if (!merged.TryGetValue(key, out ResumeEntry? existing) ||
                                 entry.LastPlayedUtc >= existing.LastPlayedUtc)
                        {
                            merged[key] = entry;
                        }
                    }

                    EnforceCap(merged);
                    string json = JsonSerializer.Serialize(merged, ResumeJsonContext.Default.DictionaryStringResumeEntry);
                    CrossProcessFileLock.WriteAllTextWithRetry(_filePath, json);
                    return merged;
                });

                lock (_gate)
                {
                    _clearInFlight = false;
                    _consecutiveFlushFailures = 0;
                    if (!_hasPendingWrite && !_disposed)
                    {
                        _cache = flushed;
                        _loadedFromDisk = true;
                    }
                }

                _lastWrittenVersion = version;
            }
            catch (Exception ex)
            {
                AppLog.Error(LogLayer.Core, nameof(ResumeStore), "Resume save failed; keeping changes pending", ex);
                lock (_gate)
                {
                    _clearInFlight = false;
                    if (_clearGeneration == clearGen)
                    {
                        if (clearFirst)
                            _pendingClear = true;

                        foreach (var (key, entry) in changes)
                        {
                            if (!_pendingChanges.ContainsKey(key))
                                _pendingChanges[key] = entry;
                        }

                        _hasPendingWrite = true;
                    }

                    _consecutiveFlushFailures++;
                    if (!_disposed && _hasPendingWrite && _consecutiveFlushFailures <= 3)
                    {
                        TimeSpan backoff = TimeSpan.FromSeconds(1 << (_consecutiveFlushFailures - 1));
                        _debounceTimer.Change(backoff, Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _debounceTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        using (var waitHandle = new ManualResetEvent(false))
        {
            if (_debounceTimer.Dispose(waitHandle))
                waitHandle.WaitOne(TimeSpan.FromSeconds(2));
        }

        Flush();
    }

    private void ScheduleSave()
    {
        _hasPendingWrite = true;
        _consecutiveFlushFailures = 0;
        if (!_disposed)
            _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
    }

    private void EnforceCap(Dictionary<string, ResumeEntry> map)
    {
        while (map.Count > _maxEntries)
        {
            string oldestKey = map.MinBy(kv => kv.Value.LastPlayedUtc).Key;
            map.Remove(oldestKey);
        }
    }

    private void EnsureLoaded()
    {
        if (_loadedFromDisk)
            return;

        if (_pendingClear || _clearInFlight)
        {
            var cleared = new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, entry) in _pendingChanges)
            {
                if (entry is not null)
                    cleared[key] = entry;
            }
            EnforceCap(cleared);
            _cache = cleared;
            _loadedFromDisk = true;
            return;
        }

        try
        {
            Dictionary<string, ResumeEntry> loaded = CrossProcessFileLock.Run(_filePath, LoadFromDiskUnlocked);
            if (_cache is not null && _pendingChanges.Count > 0)
            {
                foreach (var (key, entry) in _pendingChanges)
                {
                    if (entry is null)
                        loaded.Remove(key);
                    else
                        loaded[key] = entry;
                }
                EnforceCap(loaded);
            }

            _cache = loaded;
            _loadedFromDisk = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(LogLayer.Core, nameof(ResumeStore), "Resume file temporarily locked; retrying on next access", ex);
            _cache ??= new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private Dictionary<string, ResumeEntry> LoadFromDiskUnlocked()
    {
        // Windows paths are case-insensitive.
        var map = new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);

        if (!File.Exists(_filePath))
            return map;

        // Let transient IOException / UnauthorizedAccessException propagate so Flush() never wipes resume.json.
        string? json = CrossProcessFileLock.ReadAllTextWithRetry(_filePath);
        if (string.IsNullOrWhiteSpace(json))
            return map;

        try
        {
            var loaded = JsonSerializer.Deserialize(json, ResumeJsonContext.Default.DictionaryStringResumeEntry);
            if (loaded is null)
                return map;

            foreach (var (key, entry) in loaded)
            {
                if (!string.IsNullOrWhiteSpace(key) &&
                    entry is not null &&
                    double.IsFinite(entry.PositionSeconds) &&
                    entry.PositionSeconds >= 0)
                {
                    map[key] = entry;
                }
            }
        }
        catch (JsonException ex)
        {
            AppLog.Error(LogLayer.Core, nameof(ResumeStore), "Resume file unreadable, backing up and starting fresh", ex);
            BackupCorruptFile();
        }

        return map;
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
            AppLog.Error(LogLayer.Core, nameof(ResumeStore), "Could not back up corrupt resume file", ex);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Dictionary<string, ResumeEntry>))]
internal partial class ResumeJsonContext : JsonSerializerContext
{
}
