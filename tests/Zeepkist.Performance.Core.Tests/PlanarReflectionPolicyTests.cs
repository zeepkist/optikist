using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PlanarReflectionPolicyTests
{
    [Fact]
    public void SurfaceSwitchesCannotBypassGlobalThirtyCaptureLimit()
    {
        double last = double.NegativeInfinity; int lastFrame = -1, captures = 0;
        for (int frame = 0; frame < 120; frame++)
        {
            double now = frame / 120.0;
            if (!PlanarReflectionPolicy.CaptureDue(frame, lastFrame, now, last)) continue;
            if (captures != 0) Assert.True(now - last >= 1.0 / 30);
            last = now; lastFrame = frame; captures++;
            Assert.False(PlanarReflectionPolicy.CaptureDue(frame, lastFrame, now + 0.1, last));
        }
        Assert.InRange(captures, 25, 30);
        Assert.False(PlanarReflectionPolicy.CaptureDue(121, 120, double.NaN, last));
        Assert.False(PlanarReflectionPolicy.CaptureDue(121, 120, double.PositiveInfinity, last));
    }
    [Fact]
    public void HysteresisRetainsVisibleSurfaceUntilReplacementClearlyWins()
    {
        Assert.True(PlanarReflectionPolicy.RetainSelection(8,10));
        Assert.False(PlanarReflectionPolicy.RetainSelection(7.9f,10));
        Assert.False(PlanarReflectionPolicy.RetainSelection(0,0));
        Assert.False(PlanarReflectionPolicy.RetainSelection(float.NaN,1));
    }
}
