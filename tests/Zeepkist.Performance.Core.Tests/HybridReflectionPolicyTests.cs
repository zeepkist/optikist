using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class HybridReflectionPolicyTests
{
    [Fact]
    public void RequiresEveryShippedSsrCapabilityAndRejectsStereo()
    {
        Assert.True(HybridReflectionPolicy.SupportsScreenSpace(true, true, true, true, true, true, false));
        for (int index = 0; index < 6; index++)
        {
            var capabilities = new[] { true, true, true, true, true, true };
            capabilities[index] = false;
            Assert.False(HybridReflectionPolicy.SupportsScreenSpace(capabilities[0], capabilities[1], capabilities[2], capabilities[3], capabilities[4], capabilities[5], false));
        }
        Assert.False(HybridReflectionPolicy.SupportsScreenSpace(true, true, true, true, true, true, true));
    }
    [Theory]
    [InlineData(10, 8, 20, true)]
    [InlineData(0, 8, 20, false)]
    [InlineData(-1, 8, 20, false)]
    [InlineData(float.NaN, 8, 20, false)]
    [InlineData(10, float.PositiveInfinity, 20, false)]
    public void RoomsRequireFinitePositiveDimensions(float x, float y, float z, bool expected)
        => Assert.Equal(expected, HybridReflectionPolicy.ValidVolume(x, y, z));
}
