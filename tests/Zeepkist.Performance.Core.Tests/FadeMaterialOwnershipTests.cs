using System;
using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class FadeMaterialOwnershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CosmeticsAppliedBeforeRepeatedSetupRemainAuthoritative(bool faded)
    {
        var old = new object();
        var fresh = new object();
        var owned = new object();
        var current = new List<object> { faded ? owned : old };
        FadeMaterialOwnership.Restore(current, new[] { old }, owned);
        current[0] = fresh; // Vanilla UpdateGhostModel applies new cosmetics.
        Assert.False(FadeMaterialOwnership.Restore(current, new[] { old }, owned));
        Assert.Same(fresh, current[0]);
        var captured = current.ToArray(); // Vanilla DoSetup captures fresh materials.
        current[0] = owned;
        Assert.True(FadeMaterialOwnership.Restore(current, captured, owned));
        Assert.Same(fresh, current[0]);
    }

    [Fact]
    public void StandaloneSetupAndUnloadRestoreOnlyOwnedSlots()
    {
        var original = new[] { new object(), new object() };
        var owned = new object();
        var external = new object();
        var current = new List<object> { owned, external, external };
        Assert.True(FadeMaterialOwnership.Restore(current, original, owned));
        Assert.Same(original[0], current[0]);
        Assert.Same(external, current[1]);
        Assert.Same(external, current[2]);
        Assert.False(FadeMaterialOwnership.Restore(current, original, owned));
    }

    [Fact]
    public void SeparateRacersAndReplacedRenderersKeepTheirMaterials()
    {
        var owned = new object();
        var otherOwned = new object();
        var replacement = new object();
        var current = new List<object> { otherOwned, replacement };
        Assert.False(FadeMaterialOwnership.Restore(current, new[] { new object(), new object() }, owned));
        Assert.Same(otherOwned, current[0]);
        Assert.Same(replacement, current[1]);
        Assert.False(FadeMaterialOwnership.Restore(new List<object>(), new[] { replacement }, owned));
        Assert.False(FadeMaterialOwnership.Restore(current, Array.Empty<object>(), owned));
        Assert.False(FadeMaterialOwnership.Restore(current, new[] { replacement }, null));
    }

    [Fact]
    public void RepeatedUnchangedOwnershipChecksAllocateNothingAndRequestNoWrites()
    {
        var original = new[] { new object() };
        var current = new List<object>(original);
        var owned = new object();
        FadeMaterialOwnership.Restore(current, original, owned);
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool changed = false;
        for (int index = 0; index < 1000; index++)
            changed |= FadeMaterialOwnership.Restore(current, original, owned);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(changed);
        Assert.Equal(0, allocated);
    }
}
