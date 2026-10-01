using System;
using System.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReceivedLevelTextTests
{
    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("")]
    public void MatchesPacketLoopIncludingNullEmptyAndEmbeddedNewlines(string newline)
    {
        string[] lines = { "{", null!, "", "Unicode 🚗", "already\r\n", "}" };
        string expected = string.Empty;
        foreach (string line in lines) expected = expected + line + newline;
        Assert.Equal(expected, ReceivedLevelText.Join(lines, newline));
        Assert.Equal(string.Empty, ReceivedLevelText.Join(Array.Empty<string>(), newline));
    }

    [Fact]
    public void LargeTransfersHaveLinearOutputAndAllocations()
    {
        string[] lines = Enumerable.Repeat(new string('x', 128), 4096).ToArray();
        ReceivedLevelText.Join(lines, "\n");
        long before = GC.GetAllocatedBytesForCurrentThread();
        string result = ReceivedLevelText.Join(lines, "\n");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(4096 * 129, result.Length);
        Assert.True(allocated < result.Length * 6L, $"Allocated {allocated} bytes for {result.Length} characters.");
    }
}
