using System;
using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class OwnedMaterialSlotTests
{
    [Fact]
    public void ReusesAndRefreshesSameSourceButRetiresOnlyOwnedReplacements()
    {
        var slot = new OwnedMaterialSlot<object>();
        var source = new object();
        var retired = new List<object>();
        int refreshes = 0;
        object Clone(object original) => new object();
        void Refresh(object owned, object original) => refreshes++;
        var first = slot.Acquire(source, Clone, Refresh, retired.Add);
        Assert.Same(first, slot.Acquire(source, Clone, Refresh, retired.Add));
        Assert.Same(first, slot.Acquire(first, Clone, Refresh, retired.Add));
        Assert.Equal(1, refreshes);
        var replacement = slot.Acquire(new object(), Clone, Refresh, retired.Add);
        Assert.Equal(new[] { first }, retired);
        slot.Release(retired.Add);
        slot.Release(retired.Add);
        Assert.Equal(new[] { first, replacement }, retired);
        Assert.DoesNotContain(source, retired);
    }

    [Fact]
    public void FailedCreationPreservesExistingOwnership()
    {
        var slot = new OwnedMaterialSlot<object>();
        var source = new object();
        var first = slot.Acquire(source, original => new object(), (_, _) => { }, _ => { });
        Assert.Throws<InvalidOperationException>(() => slot.Acquire(new object(),
            _ => throw new InvalidOperationException(), (_, _) => { }, _ => { }));
        Assert.Same(first, slot.Owned);
        Assert.Same(source, slot.Source);
    }
}
