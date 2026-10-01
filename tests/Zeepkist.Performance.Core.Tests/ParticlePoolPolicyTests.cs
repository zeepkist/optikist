using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ParticlePoolPolicyTests
{
    [Fact]
    public void QueuePreservesDuplicatesAndCallbackVisibleHeadUntilRemoval()
    {
        var source = new List<int> { 2, 2, 3 };
        var queue = new IndexedFifo<int>();
        queue.Capture(source);
        Assert.Empty(source);
        Assert.Equal(2, queue.Peek(0));
        queue.Add(4); // Spawn callback frees another particle before vanilla removes the head.
        Assert.Equal(2, queue.Peek(0));
        queue.RemoveAt(0);
        queue.Restore(source);
        Assert.Equal(new[] { 2, 3, 4 }, source);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void WarmupHasSharedTimeAndIndependentPerEmitterLimits()
    {
        var budget = new ParticleWarmupBudget();
        budget.Begin(1, 100);
        for (int index = 0; index < 10; index++)
        { Assert.True(budget.TryTake(1, 100)); Assert.True(budget.TryTake(2, 100)); }
        Assert.False(budget.TryTake(1, 100));
        Assert.False(budget.TryTake(3, 102));
        budget.Begin(1, 200); // Beginning the same frame cannot reset a spent budget.
        Assert.False(budget.TryTake(3, 200));
        budget.Begin(2, 200);
        Assert.True(budget.TryTake(1, 200));
    }
}
