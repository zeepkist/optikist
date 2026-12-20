using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class AdaptiveQualityTests
{
    private readonly AdaptiveQuality _quality = new();
    private ulong _frame;

    private void Feed(QualityPreset preset, int count, double gpu, double frame = 20)
    {
        for (int i = 0; i < count; i++)
        {
            _frame++;
            _quality.Observe(preset, 60, _frame / 50.0, _frame, gpu, frame);
        }
    }

    [Theory]
    [InlineData(QualityPreset.Manual, 60, true, true)]
    [InlineData(QualityPreset.Conservative, 45, true, true)]
    [InlineData(QualityPreset.Balanced, 30, false, true)]
    [InlineData(QualityPreset.Aggressive, 15, false, false)]
    public void SustainedPressureRespectsPresetAndNearbyLights(QualityPreset preset, int rate, bool shadows, bool volume)
    {
        Feed(preset, 200, 20);
        Assert.Equal(rate, _quality.ProbeRate(60));
        Assert.Equal(1, _quality.ProbeRate(1));
        Assert.Equal(shadows, _quality.KeepShadow(100, true));
        Assert.Equal(volume, _quality.KeepVolume(100, true));
        Assert.True(_quality.KeepShadow(25, false));
        Assert.True(_quality.KeepVolume(25, false));
    }

    [Fact]
    public void QualityRecoversOneStepAtATimeAndDefaultsToManualOnLostTiming()
    {
        Feed(QualityPreset.Aggressive, 200, 20);
        Assert.True(_quality.KeepShadow(45, true));
        Assert.False(_quality.KeepShadow(45, false));
        Feed(QualityPreset.Aggressive, 100, 8);
        Assert.Equal(3, _quality.Level);
        Feed(QualityPreset.Aggressive, 100, 8);
        Assert.Equal(2, _quality.Level);
        Feed(QualityPreset.Aggressive, 35, double.NaN);
        Assert.Equal(0, _quality.Level);
    }

    [Fact]
    public void IgnoresCpuBoundFramesDuplicateSamplesSpikesAndSmallOscillations()
    {
        Feed(QualityPreset.Aggressive, 100, 20, 45);
        Feed(QualityPreset.Aggressive, 100, 16);
        Feed(QualityPreset.Aggressive, 1, 110, 110);
        for (int i = 0; i < 100; i++)
        {
            Feed(QualityPreset.Aggressive, 1, i % 2 == 0 ? 17 : 16);
            _quality.Observe(QualityPreset.Aggressive, 60, _frame / 50.0, _frame, 100, 100);
        }
        Assert.Equal(0, _quality.Level);
        Assert.Equal(QualityPreset.Manual, new PerformanceOptions().AdaptivePreset);
    }

    [Fact]
    public void ResetAndPresetChangesRestoreLimitsWithoutRaisingManualRates()
    {
        Feed(QualityPreset.Aggressive, 200, 20);
        Assert.Equal(3, _quality.Level);
        Feed(QualityPreset.Conservative, 1, 20);
        Assert.Equal(1, _quality.Level);
        Assert.InRange(_quality.ProbeRate(7), 1, 7);
        _quality.Reset();
        Assert.Equal(0, _quality.Level);
        var options = new PerformanceOptions { AdaptivePreset = (QualityPreset)44, AdaptiveTargetFps = -10 };
        options.Normalize();
        Assert.Equal(QualityPreset.Manual, options.AdaptivePreset);
        Assert.Equal(30, options.AdaptiveTargetFps);
    }

    [Fact]
    public void AdaptiveMovementCannotBypassBudgetOrOverlapForcedCaptures()
    {
        var scheduler = new ReflectionUpdateScheduler();
        scheduler.MarkRendered(0, 0, 0, 0);
        Assert.True(scheduler.ShouldRender(.01, 5, 0, 0, 15, 1, false, true));
        Assert.False(scheduler.ShouldRender(.01, 5, 0, 0, 15, 1, false, true, true));
        Assert.True(scheduler.ShouldRender(.01, 5, 0, 0, 15, 1, true, true, true));
        Assert.False(scheduler.ShouldRender(.01, 5, 0, 0, 15, 1, true, false, true));
        Assert.True(scheduler.ShouldRender(.07, 5, 0, 0, 15, 1, false, true, true));
    }
}
