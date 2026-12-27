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
    private bool _pendingClear;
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

            if (_cache!.Remove(filePath))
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
        Dictionary<string, ResumeEntry?> changes;
        bool clearFirst;
        long version;

        lock (_gate)
        {
            if (!_hasPendingWrite || _cache is null)
                return;

            _hasPendingWrite = false;
            version = ++_snapshotVersion;
            clearFirst = _pendingClear;
            _pendingClear = false;
            changes = new Dictionary<string, ResumeEntry?>(_pendingChanges, StringComparer.OrdinalIgnoreCase);
            _pendingChanges.Clear();
            _debounceTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        lock (_ioGate)
        {
            if (version <= _lastWrittenVersion)
                return;

            try
            {
                CrossProcessFileLock.Run(_filePath, () =>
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

                    lock (_gate)
                    {
                        if (!_hasPendingWrite && !_disposed)
                            _cache = merged;
                    }

                    return 0;
                });

                _lastWrittenVersion = version;
            }
            catch (Exception ex)
            {
                AppLog.Error(LogLayer.Core, nameof(ResumeStore), "Resume save failed", ex);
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
        if (_cache is not null)
            return;

        _cache = CrossProcessFileLock.Run(_filePath, LoadFromDiskUnlocked);
    }

    private Dictionary<string, ResumeEntry> LoadFromDiskUnlocked()
    {
        // Windows paths are case-insensitive.
        var map = new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);

        if (!File.Exists(_filePath))
            return map;

        try
        {
            string? json = CrossProcessFileLock.ReadAllTextWithRetry(_filePath);
            if (string.IsNullOrWhiteSpace(json))
                return map;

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
        catch (Exception ex)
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
