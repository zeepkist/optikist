using System;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PerformanceSettingsTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Short tooltip.", "Short tooltip.")]
    [InlineData("First\r\n\r\nSecond\rThird\n", "First\n\nSecond\nThird\n")]
    [InlineData("1234567890123456789012345678901234567890", "1234567890123456789012345678901234567890")]
    [InlineData("12345678901234567890123456789012345678901", "1234567890123456789012345678901234567890\n1")]
    [InlineData("1234567890123456789012345678901234567890 next", "1234567890123456789012345678901234567890\nnext")]
    [InlineData("Maximum scripted realtime reflection updates per second.", "Maximum scripted realtime reflection\nupdates per second.")]
    public void WrapsAtFortyCharactersWhilePreservingExplicitBreaks(string text, string expected)
    {
        string wrapped = PerformanceSettingsText.WrapTooltip(text);
        Assert.Equal(expected, wrapped);
        Assert.All(wrapped.Split('\n'), line => Assert.InRange(line.Length, 0, 40));
        Assert.Equal(wrapped, PerformanceSettingsText.WrapTooltip(wrapped));
    }

    [Fact]
    public void LongTooltipsPreserveEveryWordAndWarning()
    {
        const string text = "[EXPERIMENTAL - May cause game crashes]\nPrepare deterministic static-mesh groups, partitions and transforms on bounded workers when static mesh combining is enabled.";
        string wrapped = PerformanceSettingsText.WrapTooltip(text);
        Assert.StartsWith("[EXPERIMENTAL - May cause game crashes]\n", wrapped);
        Assert.All(wrapped.Split('\n'), line => Assert.InRange(line.Length, 0, 40));
        Assert.Equal(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
            wrapped.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
