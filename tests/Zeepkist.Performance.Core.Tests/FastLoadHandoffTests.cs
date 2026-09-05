using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class FastLoadHandoffTests
{
    [Fact]
    public void OnlyCompletedBootstrapCanSkipRegistrationInPresentationScene()
    {
        var handoff = new FastLoadHandoff();
        Assert.False(handoff.TryConsume("IntroScene3"));
        handoff.CompleteBootstrap(false);
        Assert.False(handoff.TryConsume("OtherScene"));
        Assert.True(handoff.TryConsume("IntroScene3"));
        Assert.False(handoff.TryConsume("IntroScene3"));
    }

    [Fact]
    public void SkipIntroAndFallbackNeverLeavePresentationHandoffArmed()
    {
        var handoff = new FastLoadHandoff();
        handoff.CompleteBootstrap(true);
        Assert.False(handoff.TryConsume("IntroScene3"));
        handoff.CompleteBootstrap(false);
        handoff.Reset();
        Assert.False(handoff.TryConsume("IntroScene3"));
    }
}
