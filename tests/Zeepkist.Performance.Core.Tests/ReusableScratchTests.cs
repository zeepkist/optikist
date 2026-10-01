using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReusableScratchTests
{
    [Fact]
    public void ReturningClearsReferencesAndPreservesCapacity()
    {
        var scratch = new ReusableScratch<object>();
        var list = scratch.Rent();
        list.Add(new object());
        int capacity = list.Capacity;
        scratch.Return();
        Assert.Empty(list);
        Assert.Same(list, scratch.Rent());
        Assert.Equal(capacity, list.Capacity);
        scratch.Return();
    }

    [Fact]
    public void NestedCallbacksCannotClearOuterScratch()
    {
        var scratch = new ReusableScratch<int>();
        var outer = scratch.Rent();
        outer.Add(7);
        var inner = scratch.Rent();
        inner.Add(9);
        scratch.Return();
        Assert.Equal(new[] { 7 }, outer);
        Assert.Empty(inner);
        scratch.Return();
        Assert.Empty(outer);
    }
}
