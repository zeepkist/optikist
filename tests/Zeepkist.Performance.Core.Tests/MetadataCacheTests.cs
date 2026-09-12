using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class MetadataCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ZeepkistPerformanceTests-" + Guid.NewGuid().ToString("N"));

    public MetadataCacheTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void AssemblyChangeRetainsWorkshopButInvalidatesLevels()
    {
        FileInfo level = CreateLevel("beta-update", "abc");
        string path = Path.Combine(_directory, "beta-cache.json");
        MetadataCache cache = MetadataCache.Empty("old");
        cache.Capture(level, ValidMetadata("uid"));
        cache.CaptureWorkshop(level.DirectoryName!, ValidWorkshop(1, "Workshop"));
        cache.Save(path);
        string reason = "";
        MetadataCache next = MetadataCache.Load(path, "new", message => reason = message);
        Assert.False(next.TryGet(level, out _));
        Assert.True(next.TryGetWorkshop(1, level.DirectoryName!, out _));
        Assert.Contains("Workshop records retained", reason);
        File.WriteAllText(Path.Combine(level.DirectoryName!, "metadata.json"), "changed");
        Assert.False(next.TryGetWorkshop(1, level.DirectoryName!, out _));
    }

    [Fact]
    public void CacheRoundTripAndLevelMutationInvalidation()
    {
        FileInfo level = CreateLevel("one", "abc");
        string cachePath = Path.Combine(_directory, "cache.json");
        MetadataCache cache = MetadataCache.Empty("mvid-a");
        Assert.True(cache.Capture(level, ValidMetadata("uid-1")));
        cache.Save(cachePath);

        MetadataCache loaded = MetadataCache.Load(cachePath, "mvid-a");
        Assert.True(loaded.TryGet(level, out RawLevelMetadata hit));
        Assert.Equal("uid-1", hit.UID);

        File.AppendAllText(level.FullName, "changed");
        Assert.False(loaded.TryGet(level, out _));
    }

    [Fact]
    public void AdjacentIndexMutationInvalidatesEntry()
    {
        FileInfo level = CreateLevel("two", "abc");
        MetadataCache cache = MetadataCache.Empty("mvid-a");
        Assert.True(cache.Capture(level, ValidMetadata("uid-2")));

        File.WriteAllText(Path.Combine(level.DirectoryName!, "indexdata.zeepindex"), "index");
        Assert.False(cache.TryGet(level, out _));
    }

    [Fact]
    public void CorruptOrWrongMvidCacheRecoversAsMiss()
    {
        string cachePath = Path.Combine(_directory, "cache.json");
        File.WriteAllText(cachePath, "not-json");
        Assert.Equal(0, MetadataCache.Load(cachePath, "mvid-a").Count);

        FileInfo level = CreateLevel("three", "abc");
        MetadataCache cache = MetadataCache.Empty("mvid-a");
        cache.Capture(level, ValidMetadata("uid-3"));
        cache.Save(cachePath);
        Assert.Equal(0, MetadataCache.Load(cachePath, "mvid-b").Count);
    }

    [Fact]
    public void SchemaOneEntriesLoadAndMigrateOnSave()
    {
        FileInfo level = CreateLevel("schema-one", "abc");
        var document = new MetadataCacheDocument
        {
            SchemaVersion = 1,
            GameAssemblyMvid = "mvid-a",
            Entries = new System.Collections.Generic.Dictionary<string, MetadataCacheEntry>
            {
                [MetadataCache.NormalizePath(level.FullName)] = new MetadataCacheEntry
                {
                    Fingerprint = MetadataCache.CreateFingerprint(level),
                    Metadata = ValidMetadata("uid-v1"),
                },
            },
        };
        string cachePath = Path.Combine(_directory, "cache-v1.json");
        File.WriteAllText(cachePath, JsonConvert.SerializeObject(document));

        MetadataCache cache = MetadataCache.Load(cachePath, "mvid-a");
        Assert.True(cache.TryGet(level, out RawLevelMetadata metadata));
        Assert.Equal("uid-v1", metadata.UID);

        cache.Save(cachePath);
        MetadataCacheDocument? migrated = JsonConvert.DeserializeObject<MetadataCacheDocument>(File.ReadAllText(cachePath));
        Assert.NotNull(migrated);
        Assert.Equal(2, migrated!.SchemaVersion);
    }

    [Fact]
    public void WorkshopMetadataUsesDirectoryFingerprintAndPrunesUnseenItems()
    {
        string firstDirectory = Path.Combine(_directory, "workshop-one");
        string secondDirectory = Path.Combine(_directory, "workshop-two");
        Directory.CreateDirectory(firstDirectory);
        Directory.CreateDirectory(secondDirectory);
        File.WriteAllText(Path.Combine(firstDirectory, "metadata.json"), "one");
        File.WriteAllText(Path.Combine(secondDirectory, "metadata.json"), "two");
        string cachePath = Path.Combine(_directory, "workshop-cache.json");

        MetadataCache initial = MetadataCache.Empty("mvid-a");
        Assert.True(initial.CaptureWorkshop(firstDirectory, ValidWorkshop(1, "One")));
        Assert.True(initial.CaptureWorkshop(secondDirectory, ValidWorkshop(2, "Two")));
        initial.Save(cachePath);

        MetadataCache loaded = MetadataCache.Load(cachePath, "mvid-a");
        Assert.True(loaded.TryGetWorkshop(1, firstDirectory, out WorkshopMetadata hit));
        Assert.Equal("One", hit.Name);
        File.AppendAllText(Path.Combine(secondDirectory, "metadata.json"), "changed");
        Assert.False(loaded.TryGetWorkshop(2, secondDirectory, out _));
        loaded.Save(cachePath);

        MetadataCache pruned = MetadataCache.Load(cachePath, "mvid-a");
        Assert.Equal(1, pruned.WorkshopCount);
        Assert.True(pruned.TryGetWorkshop(1, firstDirectory, out _));
    }

    [Fact]
    public void FailureAndBlankUidAreNeverCached()
    {
        FileInfo level = CreateLevel("four", "abc");
        MetadataCache cache = MetadataCache.Empty("mvid-a");
        Assert.False(cache.Capture(level, ValidMetadata(string.Empty)));
        RawLevelMetadata failed = ValidMetadata("uid-4");
        failed.LoadingFailed = true;
        Assert.False(cache.Capture(level, failed));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void WindowsExtendedPathUsesSameCacheKeyAsNormalPath()
    {
        if (Path.DirectorySeparatorChar != '\\')
            return;

        string normal = Path.Combine(_directory, "extended", "level.zeeplevel");
        string extended = @"\\?\" + normal;

        Assert.Equal(MetadataCache.NormalizePath(normal), MetadataCache.NormalizePath(extended));
    }

    [Fact]
    public void SaveKeepsOnlyEntriesSeenInCurrentRunAndLeavesNoTemporaryFile()
    {
        FileInfo first = CreateLevel("five", "abc");
        FileInfo second = CreateLevel("six", "def");
        string cachePath = Path.Combine(_directory, "cache.json");
        MetadataCache initial = MetadataCache.Empty("mvid-a");
        initial.Capture(first, ValidMetadata("uid-5"));
        initial.Capture(second, ValidMetadata("uid-6"));
        initial.Save(cachePath);

        MetadataCache loaded = MetadataCache.Load(cachePath, "mvid-a");
        Assert.True(loaded.TryGet(first, out _));
        loaded.Save(cachePath);

        MetadataCache pruned = MetadataCache.Load(cachePath, "mvid-a");
        Assert.Equal(1, pruned.Count);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp-*", SearchOption.AllDirectories));
        Assert.False(File.Exists(cachePath + ".bak"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }

    private FileInfo CreateLevel(string name, string contents)
    {
        string levelDirectory = Path.Combine(_directory, name);
        Directory.CreateDirectory(levelDirectory);
        string path = Path.Combine(levelDirectory, name + ".zeeplevel");
        File.WriteAllText(path, contents);
        return new FileInfo(path);
    }

    private static RawLevelMetadata ValidMetadata(string uid)
        => new RawLevelMetadata
        {
            UID = uid,
            Author = "author",
            TimeAuthor = 10f,
            TimeGold = 11f,
            TimeSilver = 12f,
            TimeBronze = 13f,
        };

    private static WorkshopMetadata ValidWorkshop(ulong itemId, string name)
        => new WorkshopMetadata
        {
            ItemId = itemId,
            Name = name,
            Author = "author",
            AuthorSteamId = 10,
            AuthorSteamName = "steam-name",
            PreviewUrl = "preview",
        };
}
