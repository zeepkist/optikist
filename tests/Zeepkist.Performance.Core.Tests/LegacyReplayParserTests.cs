using System;
using System.IO;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class LegacyReplayParserTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "ZeepkistPerformanceReplayTests-" + Guid.NewGuid().ToString("N"));

    public LegacyReplayParserTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void ParsesVanillaLegacyReplayFields()
    {
        FileInfo file = Write("uid,Level,Author\n12.5,3,7\nja,2\nruid,metadata");

        Assert.True(LegacyReplayParser.TryRead(file, out LegacyReplayData replay));
        Assert.Equal("uid", replay.UID);
        Assert.Equal("Level", replay.LevelName);
        Assert.Equal("Author", replay.Author);
        Assert.Equal(12.5f, replay.Time);
        Assert.Equal(new[] { 3f, 7f }, replay.Splits);
        Assert.True(replay.UseTime);
        Assert.Equal(2, replay.AmountOfPlayers);
        Assert.Equal("ruid", replay.RUID);
    }

    [Theory]
    [InlineData("")]
    [InlineData("only-one-line")]
    [InlineData(",Level,Author\n12.5")]
    public void FailedReplayRemainsRecoverableBecauseParserRejectsIt(string contents)
        => Assert.False(LegacyReplayParser.TryRead(Write(contents), out _));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }

    private FileInfo Write(string contents)
    {
        string path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".zeeptime");
        File.WriteAllText(path, contents);
        return new FileInfo(path);
    }
}
