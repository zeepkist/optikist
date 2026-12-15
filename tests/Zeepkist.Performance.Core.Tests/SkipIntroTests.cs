using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class SkipIntroTests
{
    [Fact]
    public void SkipIntroDefaultsOnWithoutFastLoading()
    {
        Assert.True(new PerformanceOptions().SkipIntro);
        Assert.Null(typeof(PerformanceOptions).GetField("EnableFastGameLoad"));
        Assert.Null(typeof(PerformanceOptions).GetField("EnableLevelLoadBatching"));
        Assert.Null(typeof(PerformanceOptions).GetField("EnableSelectedLevelPreparation"));
    }
}
