using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class CentralLevelIndexTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "optikist-index-" + Guid.NewGuid().ToString("N"));
    public CentralLevelIndexTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    private FileInfo Level(string directory, string uid = "correct-uid")
    {
        string path = Path.Combine(_root, directory, "same.zeeplevel");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"level\":{\"UID\":\"" + uid + "\"},\"author\":{\"name\":\"Author\"}}");
        return new FileInfo(path);
    }

    [Fact]
    public void MatchesVanillaHashAndIgnoresCaseAndExtendedIoPrefixes()
    {
        FileInfo level = Level("hash");
        string directory = Path.Combine(_root, "LevelIndexes");
        string vanilla = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(level.FullName.ToLowerInvariant()))).ToLowerInvariant();
        string path = LevelIndexPath.GetCentralPath(level.FullName, directory);
        Assert.Equal(Path.Combine(directory, vanilla + ".zeepindex"), path);
        Assert.Equal(path, LevelIndexPath.GetCentralPath(level.FullName.ToUpperInvariant(), directory));
        Assert.Equal(path, LevelIndexPath.GetCentralPath(@"\\?\" + level.FullName, directory));
        Assert.Equal(LevelIndexPath.GetCentralPath(@"\\server\share\same.zeeplevel", directory),
            LevelIndexPath.GetCentralPath(@"\\?\UNC\server\share\same.zeeplevel", directory));
    }

    [Fact]
    public void SameFilenameInDifferentDirectoriesHasIndependentMetadata()
    {
        FileInfo first = Level("first", "uid-one");
        FileInfo second = Level("second", "uid-two");
        string indexRoot = Path.Combine(_root, "LevelIndexes");
        string firstIndex = LevelIndexPath.GetCentralPath(first.FullName, indexRoot);
        string secondIndex = LevelIndexPath.GetCentralPath(second.FullName, indexRoot);
        Assert.NotEqual(firstIndex, secondIndex);
        Assert.True(LevelMetadataParser.TryRead(first, firstIndex, true, out RawLevelMetadata one));
        Assert.True(LevelMetadataParser.TryRead(second, secondIndex, true, out RawLevelMetadata two));
        Assert.Equal("uid-one", one.UID);
        Assert.Equal("uid-two", two.UID);
        Assert.True(File.Exists(firstIndex));
        Assert.True(File.Exists(secondIndex));
        Assert.False(File.Exists(Path.Combine(first.DirectoryName!, "indexdata.zeepindex")));
    }

    [Theory]
    [InlineData("broken json")]
    [InlineData("{\"indexVersion\":1,\"UID\":\"stale-uid\"}")]
    [InlineData("{\"indexVersion\":2,\"UID\":\"\"}")]
    public void InvalidCentralIndexesAreRebuiltFromTheLevel(string indexContents)
    {
        FileInfo level = Level("rebuild");
        string index = Path.Combine(_root, "replacement.zeepindex");
        File.WriteAllText(index, indexContents);
        File.WriteAllText(Path.Combine(level.DirectoryName!, "indexdata.zeepindex"), "{\"indexVersion\":2,\"UID\":\"wrong-uid\"}");
        Assert.True(LevelMetadataParser.TryRead(level, index, true, out RawLevelMetadata metadata));
        Assert.Equal("correct-uid", metadata.UID);
        Assert.Contains("correct-uid", File.ReadAllText(index));
    }

    [Fact]
    public void IndexWriteFailureDoesNotDiscardReadableMetadata()
    {
        FileInfo level = Level("write-failure");
        string blocker = Path.Combine(_root, "not-a-directory");
        File.WriteAllText(blocker, "blocker");
        Assert.True(LevelMetadataParser.TryRead(level, Path.Combine(blocker, "index.zeepindex"), true, out RawLevelMetadata metadata));
        Assert.Equal("correct-uid", metadata.UID);
        Assert.False(metadata.LoadingFailed);
    }

    [Fact]
    public void InvalidIndexWritePathDoesNotDiscardReadableMetadata()
    {
        FileInfo level = Level("invalid-index-path");
        Assert.True(LevelMetadataParser.TryRead(level, "invalid\0index", true, out RawLevelMetadata metadata));
        Assert.Equal("correct-uid", metadata.UID);
        Assert.False(metadata.LoadingFailed);
    }

    [Fact]
    public void CacheTracksCentralIndexChangesDeletionAndPathIdentity()
    {
        FileInfo level = Level("cache");
        string index = Path.Combine(_root, "central.zeepindex");
        File.WriteAllText(index, "one");
        MetadataCache cache = MetadataCache.Empty("mvid");
        var metadata = new RawLevelMetadata { UID = "uid" };
        Assert.True(cache.Capture(level, index, metadata));
        Assert.True(cache.TryGet(level, index, out _));
        File.WriteAllText(index, "changed-length");
        Assert.False(cache.TryGet(level, index, out _));
        Assert.True(cache.Capture(level, index, metadata));
        File.Delete(index);
        Assert.False(cache.TryGet(level, index, out _));
        Assert.True(cache.Capture(level, index, metadata));
        Assert.False(cache.TryGet(level, Path.Combine(_root, "other-missing-index"), out _));
    }

    [Fact]
    public void OldSchemaDropsLevelFingerprintsAndPreservesCompatibleWorkshopEntries()
    {
        FileInfo level = Level("migration");
        string workshop = Path.Combine(_root, "workshop");
        Directory.CreateDirectory(workshop);
        var cache = MetadataCache.Empty("mvid");
        Assert.True(cache.Capture(level, new RawLevelMetadata { UID = "old-uid" }));
        Assert.True(cache.CaptureWorkshop(workshop, new WorkshopMetadata { ItemId = 42, Name = "Workshop" }));
        string path = Path.Combine(_root, "cache.json");
        cache.Save(path);
        var document = JsonConvert.DeserializeObject<MetadataCacheDocument>(File.ReadAllText(path))!;
        document.SchemaVersion = 2;
        File.WriteAllText(path, JsonConvert.SerializeObject(document));
        MetadataCache migrated = MetadataCache.Load(path, "mvid");
        Assert.Equal(0, migrated.Count);
        Assert.True(migrated.TryGetWorkshop(42, workshop, out _));
        Assert.Equal(1, migrated.WorkshopCount);
        Assert.Equal(0, MetadataCache.Load(path, "other-mvid").WorkshopCount);
    }
}
