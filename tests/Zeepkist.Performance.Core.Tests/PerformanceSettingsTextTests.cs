using System;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PerformanceSettingsTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Short tooltip.", "Short tooltip.")]
    [InlineData("First\r\n\r\nSecond\rThird\n", "First\n\nSecond Third\n")]
    [InlineData("1234567890123456789012345678901234567890", "1234567890123456789012345678901234567890")]
    [InlineData("12345678901234567890123456789012345678901", "1234567890123456789012345678901234567890\n1")]
    [InlineData("1234567890123456789012345678901234567890 next", "1234567890123456789012345678901234567890\nnext")]
    [InlineData("Maximum scripted realtime reflection updates per second.", "Maximum scripted realtime reflection\nupdates per second.")]
    [InlineData("Load level previews in the\nbackground for smoother browsing.", "Load level previews in the background\nfor smoother browsing.")]
    [InlineData("Use less memory for other players' soapboxes.", "Use less memory for other\nplayers' soapboxes.")]
    [InlineData("  Load  levels\t faster. \n", "Load levels faster.\n")]
    public void WrapsAtFortyCharactersWhileReflowingParagraphs(string text, string expected)
    {
        string wrapped = PerformanceSettingsText.WrapTooltip(text);
        Assert.Equal(expected, wrapped);
        Assert.All(wrapped.Split('\n'), line => Assert.InRange(line.Length, 0, 40));
        Assert.Equal(wrapped, PerformanceSettingsText.WrapTooltip(wrapped));
    }

    [Fact]
    public void LongTooltipsPreserveEveryWordAndWarning()
    {
        const string text = "[EXPERIMENTAL - May cause game crashes]\n\nGroup level blocks that do not move to improve performance. Takes effect next level.";
        string wrapped = PerformanceSettingsText.WrapTooltip(text);
        Assert.StartsWith("[EXPERIMENTAL - May cause game crashes]\n\n", wrapped);
        Assert.All(wrapped.Split('\n'), line => Assert.InRange(line.Length, 0, 40));
        Assert.Equal(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
            wrapped.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
