using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class BetaStartupTests
{
    [Fact]
    public void PreloadsActivateInOrderOnceWithStartBarrier()
    {
        var sequence = new BetaPreloadSequence();
        for (int index = 0; index < 3; index++)
        {
            Assert.True(sequence.TryNext(index + 1, 3, out int actual));
            Assert.Equal(index, actual);
            sequence.Activated(index + 1);
            Assert.False(sequence.TryNext(index + 1, 3, out _));
            Assert.False(sequence.Ready(index + 1, 3));
        }
        Assert.True(sequence.Ready(4, 3));
        Assert.False(sequence.TryNext(4, 3, out _));
    }

    [Fact]
    public void MissingOrAlreadyActiveObjectsNeedNoPresentationDelay()
    {
        var sequence = new BetaPreloadSequence();
        Assert.True(sequence.TryNext(1, 2, out _));
        Assert.True(sequence.TryNext(1, 2, out _));
        Assert.True(sequence.Ready(1, 2));
        Assert.True(new BetaPreloadSequence().Ready(0, 0));
    }

    [Fact]
    public void ThroughputBudgetIsSharedAndResetsOnlyOnNextFrame()
    {
        var budget = new FastLoadFrameBudget();
        Assert.Equal(25, FastLoadFrameBudget.BudgetMilliseconds);
        Assert.False(budget.IsExpired(0, 100));
        Assert.False(budget.IsExpired(0, 124.99));
        Assert.True(budget.IsExpired(0, 125));
        Assert.True(budget.IsExpired(0, 126));
        Assert.False(budget.IsExpired(1, 130));
    }
}
