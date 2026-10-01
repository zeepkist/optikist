using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class MeshLodPolicyTests
{
    [Fact]
    public void CursorAdvancesWithoutRepeatingBoundaryAndWrapsAtEnd()
    {
        Assert.Equal(201, MeshLodPolicy.NextCursor(200, 400));
        Assert.Equal(0, MeshLodPolicy.NextCursor(399, 400));
        Assert.False(MeshLodPolicy.ShouldYield(true, 5000, 100));
        Assert.True(MeshLodPolicy.ShouldYield(false, 201, 0));
        Assert.True(MeshLodPolicy.ShouldYield(false, 1, 2));
    }

    [Theory]
    [InlineData(9, false, false, 2)]
    [InlineData(9, true, true, 1)]
    [InlineData(10, false, false, 1)]
    [InlineData(10, false, true, 2)]
    [InlineData(20, false, true, 0)]
    public void ShadowBandsPreserveStrictBoundaries(float distance, bool single, bool twice, int expected)
        => Assert.Equal(expected, MeshLodPolicy.ShadowMode(distance, 10, 20, single, twice));

    [Fact]
    public void ShadowCacheVerifiesWithinFourFramesAndImmediatelyOnChanges()
    {
        Assert.False(MeshLodPolicy.ShouldVerifyShadow(13, 10, false));
        Assert.True(MeshLodPolicy.ShouldVerifyShadow(14, 10, false));
        Assert.True(MeshLodPolicy.ShouldVerifyShadow(11, 10, true));
        Assert.True(MeshLodPolicy.ShouldVerifyShadow(int.MinValue + 2, int.MaxValue - 2, false));
    }
}
