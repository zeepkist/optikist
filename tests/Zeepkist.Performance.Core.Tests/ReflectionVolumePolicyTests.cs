using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReflectionVolumePolicyTests
{
    [Theory]
    [InlineData(10, 8, 20, true)]
    [InlineData(0, 8, 20, false)]
    [InlineData(-1, 8, 20, false)]
    [InlineData(float.NaN, 8, 20, false)]
    [InlineData(10, float.PositiveInfinity, 20, false)]
    public void RoomsRequireFinitePositiveDimensions(float x, float y, float z, bool expected)
        => Assert.Equal(expected, ReflectionVolumePolicy.ValidVolume(x, y, z));
}
