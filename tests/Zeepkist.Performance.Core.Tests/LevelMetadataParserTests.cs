using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class LevelMetadataParserTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "ZeepkistPerformanceParserTests-" + Guid.NewGuid().ToString("N"));

    public LevelMetadataParserTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void QueuedParserMatchesLegacyAndCurrentMetadata()
    {
        foreach (string payload in new[] { "0,Author,uid\nignored\n10,11,12,13\nblocks",
            "{\"level\":{\"UID\":\"uid\"},\"author\":{\"name\":\"Author\"},\"blox\":[]}" })
        {
            FileInfo file = WriteLevel(Guid.NewGuid().ToString("N"), payload);
            Assert.True(LevelMetadataParser.TryRead(file, false, out var expected));
            Assert.True(LevelMetadataParser.ParseInput(LevelMetadataParser.ReadInput(file, false), out var actual));
            Assert.Equal(Newtonsoft.Json.JsonConvert.SerializeObject(expected), Newtonsoft.Json.JsonConvert.SerializeObject(actual));
        }
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("{\"indexVersion\":1,\"UID\":\"old\"}")]
    public void QueuedParserRetriesInvalidIndexAndReusesReplacement(string index)
    {
        FileInfo file = WriteLevel("retry", "{\"level\":{\"UID\":\"uid\"},\"blox\":[]}");
        File.WriteAllText(Path.Combine(file.DirectoryName!, "indexdata.zeepindex"), index);
        var first = LevelMetadataParser.ReadInput(file, false);
        Assert.True(first.Index);
        Assert.False(LevelMetadataParser.ParseInput(first, out _));
        Assert.True(LevelMetadataParser.ParseInput(LevelMetadataParser.ReadInput(file, true), out var metadata));
        LevelMetadataParser.WriteReplacementIndex(file, metadata);
        Assert.True(LevelMetadataParser.ParseInput(LevelMetadataParser.ReadInput(file, false), out var cached));
        Assert.Equal("uid", cached.UID);
    }

    [Fact]
    public void OversizedPayloadStreamsWithoutRetainingJson()
    {
        FileInfo file = WriteLevel("large", "{\"level\":{\"UID\":\"large\"},\"blox\":[\"" + new string('x', 9 * 1024 * 1024) + "\"]}");
        var input = LevelMetadataParser.ReadInput(file, false);
        Assert.Empty(input.Text);
        Assert.True(input.StreamingTicks > 0);
        Assert.True(LevelMetadataParser.ParseInput(input, out var metadata));
        Assert.Equal("large", metadata.UID);
    }

    [Fact]
    public void LegacyParserReadsOnlyIdentityAndMedalRows()
    {
        FileInfo file = WriteLevel("legacy", "0,Author,uid-legacy\nignored\n10,11,12,13\nlarge,block,payload");

        Assert.True(LevelMetadataParser.TryRead(file, false, out RawLevelMetadata metadata));
        Assert.Equal("uid-legacy", metadata.UID);
        Assert.Equal("Author", metadata.Author);
        Assert.Equal(10f, metadata.TimeAuthor);
        Assert.Equal(13f, metadata.TimeBronze);
        Assert.False(metadata.UseLevelV15Data);
    }

    [Fact]
    public void CurrentParserSkipsBlockPayloadAndWritesVersionTwoIndex()
    {
        FileInfo file = WriteLevel("current", """
            {
              "jsonVersion": 3,
              "level": { "UID": "uid-current" },
              "author": { "name": "Builder", "collaborators": "Friend", "nameOverride": "Alias" },
              "medals": { "isLegit": true, "author": 20, "gold": 22, "silver": 24, "bronze": 27 },
              "blox": [ { "blockID": 1, "properties": [1,2,3] } ]
            }
            """);

        Assert.True(LevelMetadataParser.TryRead(file, true, out RawLevelMetadata metadata));
        Assert.Equal("uid-current", metadata.UID);
        Assert.Equal("Builder", metadata.Author);
        Assert.True(metadata.UseLevelV15Data);

        string indexPath = Path.Combine(file.DirectoryName!, "indexdata.zeepindex");
        JObject index = JObject.Parse(File.ReadAllText(indexPath));
        Assert.Equal(2, (int?)index["indexVersion"]);
        Assert.Equal("uid-current", (string?)index["UID"]);
    }

    [Fact]
    public void VersionOneOrCorruptIndexFallsBackToLevelAndIsReplaced()
    {
        FileInfo file = WriteLevel("upgrade", """
            {"level":{"UID":"uid-upgrade"},"author":{"name":"A"},"medals":{"author":1},"blox":[]}
            """);
        string indexPath = Path.Combine(file.DirectoryName!, "indexdata.zeepindex");
        File.WriteAllText(indexPath, "{\"indexVersion\":1,\"UID\":\"stale\"}");

        Assert.True(LevelMetadataParser.TryRead(file, true, out RawLevelMetadata metadata));
        Assert.Equal("uid-upgrade", metadata.UID);
        Assert.Equal(2, (int?)JObject.Parse(File.ReadAllText(indexPath))["indexVersion"]);

        File.WriteAllText(indexPath, "not-json");
        Assert.True(LevelMetadataParser.TryRead(file, true, out metadata));
        Assert.Equal("uid-upgrade", metadata.UID);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{broken")]
    [InlineData("0,Author,\nignored\n1,2,3,4")]
    public void BlankOrMalformedMetadataIsRejected(string contents)
    {
        FileInfo file = WriteLevel("bad-" + Guid.NewGuid().ToString("N"), contents);
        Assert.False(LevelMetadataParser.TryRead(file, false, out _));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }

    private FileInfo WriteLevel(string name, string contents)
    {
        string directory = Path.Combine(_directory, name);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name + ".zeeplevel");
        File.WriteAllText(path, contents);
        return new FileInfo(path);
    }
}
