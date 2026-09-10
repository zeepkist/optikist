using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PerformanceSettingPresetsTests
{
    [Fact]
    public void WheelDistancePresetsAndDefaultMatchQualityLabels()
    {
        Assert.Equal(new float[] { 16, 32, 64, 80, 128 }, PerformanceSettingPresets.WheelDistances);
        Assert.Equal(new[] { "Performance", "Balanced", "High", "Very High", "Extreme" },
            PerformanceSettingPresets.WheelDistanceLabels);
        Assert.Equal(32f, new PerformanceOptions().WheelPhysicsLodStartDistance);
    }

    [Fact]
    public void EveryWheelFrequencySurvivesRuntimeNormalization()
    {
        Assert.Equal(new[] { 30, 15, 4, 2 }, PerformanceSettingPresets.WheelIntervals);
        foreach (int interval in PerformanceSettingPresets.WheelIntervals)
        {
            var options = new PerformanceOptions { DistantWheelRaycastInterval = interval };
            options.Normalize();
            Assert.Equal(interval, options.DistantWheelRaycastInterval);
        }
        Assert.Equal(4, new PerformanceOptions().DistantWheelRaycastInterval);
    }

    [Fact]
    public void ShadowFacePresetsRetainBalancedDefault()
    {
        Assert.Equal(new[] { 6, 12, 18, 32 }, PerformanceSettingPresets.ShadowFaces);
        Assert.Equal("Balanced (12)", PerformanceSettingPresets.Label(
            new PerformanceOptions().CustomLightShadowFaceBudget,
            PerformanceSettingPresets.ShadowFaces, PerformanceSettingPresets.ShadowFaceLabels));
    }

    [Fact]
    public void ExistingCustomValuesAreNotSilentlyChanged()
    {
        Assert.Equal("Custom (40)", PerformanceSettingPresets.Label(40f,
            PerformanceSettingPresets.WheelDistances, PerformanceSettingPresets.WheelDistanceLabels));
        Assert.Equal("Custom (0)", PerformanceSettingPresets.Label(0,
            PerformanceSettingPresets.ShadowFaces, PerformanceSettingPresets.ShadowFaceLabels));
    }

    [Fact]
    public void InternalBudgetsAndCurrentBooleanDefaultsSurviveNormalization()
    {
        var options = new PerformanceOptions();
        options.Normalize();
        Assert.Equal(50, options.LevelLoadBudgetMs);
        Assert.Equal(50, options.StaticMeshCombineBuildBudgetMs);
        Assert.True(options.EnableRealtimeProbeThrottling);
        Assert.True(options.EnableScriptedProbeTimeSlicing);
        Assert.True(options.EnableCameraOriginRacerReflections);
        Assert.True(options.EnableLightLodScheduler);
        Assert.False(options.LogStartupSummary);
        Assert.False(options.EnableStaticLevelMeshCombining);
        Assert.False(options.EnableDynamicOcclusionCulling);
        Assert.False(options.EnableDistantWheelPhysicsLod);
    }
}
