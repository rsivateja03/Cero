using Cero.Core.Persistence;

namespace Cero.Core.Tests;

public sealed class ResumeStoreTests : IDisposable
{
    private readonly string _tempDir;

    public ResumeStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroResumeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void SetGetRemove_IsCaseInsensitiveAndPersists()
    {
        string resumePath = Path.Combine(_tempDir, "resume.json");
        string backupPath = Path.Combine(_tempDir, "resume.bak.json");

        using (var store = new ResumeStore(resumePath, backupPath, TimeSpan.FromSeconds(30)))
        {
            store.Set(@"C:\Videos\Movie.mkv", 123.5);
            Assert.Equal(123.5, store.Get(@"c:\videos\movie.mkv"));
            store.Flush();
        }

        using (var reloaded = new ResumeStore(resumePath, backupPath))
        {
            Assert.Equal(123.5, reloaded.Get(@"C:\VIDEOS\MOVIE.MKV"));
            reloaded.Remove(@"c:\videos\movie.mkv");
            Assert.Null(reloaded.Get(@"C:\Videos\Movie.mkv"));
            reloaded.Flush();
        }
    }

    [Fact]
    public void EvictsLeastRecentlyPlayedEntry()
    {
        string resumePath = Path.Combine(_tempDir, "lru.json");
        string backupPath = Path.Combine(_tempDir, "lru.bak.json");
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        using var store = new ResumeStore(resumePath, backupPath, TimeSpan.FromSeconds(30), maxEntries: 3, timeProvider: clock);

        store.Set("a.mkv", 10);
        clock.Advance(TimeSpan.FromMinutes(1));
        store.Set("b.mkv", 20);
        clock.Advance(TimeSpan.FromMinutes(1));
        store.Set("c.mkv", 30);

        // Refresh "a.mkv" so "b.mkv" becomes the oldest LastPlayedUtc.
        clock.Advance(TimeSpan.FromMinutes(1));
        store.Set("a.mkv", 15);

        clock.Advance(TimeSpan.FromMinutes(1));
        store.Set("d.mkv", 40);

        Assert.Equal(3, store.Count);
        Assert.Equal(15, store.Get("a.mkv"));
        Assert.Null(store.Get("b.mkv"));
        Assert.Equal(30, store.Get("c.mkv"));
        Assert.Equal(40, store.Get("d.mkv"));
    }

    [Fact]
    public void IgnoresInvalidPositionsAndBacksUpCorruptFile()
    {
        string resumePath = Path.Combine(_tempDir, "corrupt.json");
        string backupPath = Path.Combine(_tempDir, "corrupt.bak.json");
        File.WriteAllText(resumePath, "not-valid-json");

        using var store = new ResumeStore(resumePath, backupPath, TimeSpan.FromSeconds(30));
        Assert.Equal(0, store.Count);
        Assert.True(File.Exists(backupPath));

        store.Set("bad.mkv", double.NaN);
        store.Set("neg.mkv", -5);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Clear_RemovesAllEntriesAndPersists()
    {
        string resumePath = Path.Combine(_tempDir, "clear.json");
        string backupPath = Path.Combine(_tempDir, "clear.bak.json");

        using (var store = new ResumeStore(resumePath, backupPath, TimeSpan.FromSeconds(30)))
        {
            store.Set("a.mkv", 25);
            store.Set("b.mkv", 50);
            Assert.Equal(2, store.Clear());
            Assert.Equal(0, store.Count);
            store.Flush();
        }

        using var reloaded = new ResumeStore(resumePath, backupPath);
        Assert.Equal(0, reloaded.Count);
    }

    [Fact]
    public void Dispose_FlushesPendingWriteWithoutThrowing()
    {
        string resumePath = Path.Combine(_tempDir, "dirty-dispose.json");
        string backupPath = Path.Combine(_tempDir, "dirty-dispose.bak.json");

        using (var store = new ResumeStore(resumePath, backupPath, TimeSpan.FromSeconds(30)))
        {
            store.Set("dirty.mkv", 42.0);
        }

        using var reloaded = new ResumeStore(resumePath, backupPath);
        Assert.Equal(42.0, reloaded.Get("dirty.mkv"));
    }

    private sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}

