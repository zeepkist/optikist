using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class BootPreloadTests
{
    [Fact]
    public void ActivatesObjectsInOrderWithConfiguredWaitsAndSettlesBeforeStartup()
    {
        var sequence = new BootPreloadSequence();
        var activations = new List<int>();
        for (int frame = 0; frame < 8; frame++)
        {
            int item = sequence.Tick(2, 2);
            if (item >= 0) activations.Add(item);
            if (frame < 3) Assert.Empty(activations);
        }
        Assert.Equal(new[] { 0, 1 }, activations);
        Assert.False(sequence.Ready);
        for (int frame = 0; frame < 4; frame++) Assert.Equal(-1, sequence.Tick(2, 2));
        Assert.True(sequence.Ready);
        Assert.Equal(2, sequence.Step);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AtLeastOneWaitFrameIsRequired(int waitFrames)
    {
        var sequence = new BootPreloadSequence();
        Assert.Equal(-1, sequence.Tick(1, waitFrames));
        Assert.Equal(-1, sequence.Tick(1, waitFrames));
        Assert.Equal(0, sequence.Tick(1, waitFrames));
    }

    [Fact]
    public void ResumesVanillaProgressWithoutReactivatingCompletedManagers()
    {
        var sequence = new BootPreloadSequence(2, 0);
        Assert.Equal(2, sequence.Tick(3, 10));
        Assert.Equal(3, sequence.Step);
        Assert.Equal(-1, sequence.WaitCounter);
        Assert.Equal(-1, sequence.Tick(3, 10));
    }

    [Fact]
    public void EmptyPreloadsStillAllowFiveFramesForManagersToSettle()
    {
        var sequence = new BootPreloadSequence();
        for (int frame = 0; frame < 4; frame++)
        {
            Assert.Equal(-1, sequence.Tick(0, 2));
            Assert.False(sequence.Ready);
        }
        sequence.Tick(0, 2);
        Assert.True(sequence.Ready);
    }
}
