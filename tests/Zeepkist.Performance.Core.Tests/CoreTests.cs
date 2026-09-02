using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class CoreTests
{
    [Fact]
    public void OptionsNormalizeBudgetsAndResolution()
    {
        var options = new PerformanceOptions
        {
            LevelLoadBudgetMs = 0,
            DistantWheelRaycastInterval = 99,
            RealtimeProbeUpdatesPerSecond = 0,
            RealtimeProbeMovementThreshold = 1000f,
            ReflectedSkyCubemapResolution = 1000,
        };

        options.Normalize();

        Assert.Equal(1, options.LevelLoadBudgetMs);
        Assert.Equal(16, options.DistantWheelRaycastInterval);
        Assert.Equal(1, options.RealtimeProbeUpdatesPerSecond);
        Assert.Equal(100f, options.RealtimeProbeMovementThreshold);
        Assert.Equal(2048, options.ReflectedSkyCubemapResolution);
        Assert.True(PerformanceOptions.IsSupportedCubemapResolution(256));
        Assert.True(PerformanceOptions.IsSupportedCubemapResolution(2048));
        Assert.False(PerformanceOptions.IsSupportedCubemapResolution(128));
    }

    [Theory]
    [InlineData("1,2,3")]
    [InlineData("1,2,")]
    [InlineData("\"hello,world\",2,3")]
    [InlineData("\"hello\"\"world,again\",2,3")]
    [InlineData("1,,3,4")]
    public void FastCsvMatchesVanillaForSupportedRows(string row)
    {
        Assert.True(LegacyCsvParser.TrySplit(row, out string[] actual));
        Assert.Equal(VanillaSplit(row), actual);
    }

    [Theory]
    [InlineData("single")]
    [InlineData("")]
    [InlineData("\"unterminated,field")]
    [InlineData("\"final quoted field\"")]
    public void FastCsvRejectsRowsThatNeedVanillaFallback(string row)
        => Assert.False(LegacyCsvParser.TrySplit(row, out _));

    [Fact]
    public void BoundedPoolRetainsAtMostCapacity()
    {
        int created = 0;
        var pool = new BoundedObjectPool<object>(() =>
        {
            created++;
            return new object();
        }, 2);

        object first = pool.Rent();
        object second = pool.Rent();
        object third = pool.Rent();
        Assert.Equal(3, created);
        Assert.True(pool.Return(first));
        Assert.True(pool.Return(second));
        Assert.False(pool.Return(third));
        Assert.Equal(2, pool.Count);
        Assert.Same(second, pool.Rent());
        Assert.Same(first, pool.Rent());
    }

    [Theory]
    [InlineData(true, true, true, true, true, true, true, true, true, true, true, true, true, true)]
    [InlineData(false, true, true, true, true, true, true, true, true, true, true, false, false, false)]
    [InlineData(true, false, true, true, true, true, true, true, true, true, true, false, false, false)]
    [InlineData(true, true, false, true, true, true, true, true, true, true, true, false, false, false)]
    [InlineData(true, true, true, true, false, true, true, true, true, true, true, true, false, false)]
    [InlineData(true, true, true, true, true, true, false, true, true, true, true, true, false, false)]
    [InlineData(true, true, true, true, true, true, true, false, true, true, true, true, true, false)]
    [InlineData(true, true, true, true, true, true, true, true, false, true, true, true, true, false)]
    [InlineData(true, true, true, true, true, true, true, true, true, false, true, true, true, false)]
    [InlineData(true, true, true, true, true, true, true, true, true, true, false, true, true, false)]
    public void EffectiveLightMatrix(
        bool category,
        bool online,
        bool distance,
        bool logic,
        bool globalVolume,
        bool categoryVolume,
        bool blockVolume,
        bool globalShadows,
        bool globalVolumeShadows,
        bool categoryVolumeShadows,
        bool unityShadows,
        bool expectedUnity,
        bool expectedVolume,
        bool expectedVolumeShadows)
    {
        EffectiveLightState result = LightStateEvaluator.Evaluate(new LightStateInputs(
            category,
            online,
            distance,
            logic,
            globalVolume,
            categoryVolume,
            blockVolume,
            globalShadows,
            globalVolumeShadows,
            categoryVolumeShadows,
            unityShadows));
        Assert.Equal(expectedUnity, result.UnityEnabled);
        Assert.Equal(expectedVolume, result.VolumetricEnabled);
        Assert.Equal(expectedVolumeShadows, result.VolumetricShadows);
    }

    [Fact]
    public void LogicLightChangeDetectionIsFieldSpecific()
    {
        var before = new LogicLightSnapshot(100, 200, 1, 2, 3, 400, true, false);
        var same = new LogicLightSnapshot(100, 200, 1, 2, 3, 400, true, false);
        var changed = new LogicLightSnapshot(101, 200, 1, 9, 3, 401, false, true);

        Assert.Equal(LogicLightChange.None, same.CompareTo(before));
        Assert.Equal(
            LogicLightChange.Range | LogicLightChange.Color | LogicLightChange.Intensity | LogicLightChange.Type | LogicLightChange.Volumetric,
            changed.CompareTo(before));
    }

    [Fact]
    public void FrameSchedulerUsesStablePhasesAndImmediateOverride()
    {
        Assert.True(FrameSchedulers.ShouldRunPhase(10, 2, 4, true));
        Assert.True(FrameSchedulers.ShouldRunPhase(10, 2, 4, false));
        Assert.False(FrameSchedulers.ShouldRunPhase(11, 2, 4, false));
        Assert.True(FrameSchedulers.ShouldRunPhase(-2, 2, 4, false));
    }

    [Fact]
    public void ReflectionSchedulerSuppressesUnfinishedAndTracksTimeAndMovement()
    {
        var scheduler = new ReflectionUpdateScheduler();
        Assert.True(scheduler.ShouldRender(0, 0, 0, 0, 10, 1, false, true));
        scheduler.MarkRendered(0, 0, 0, 0);
        Assert.False(scheduler.ShouldRender(1, 10, 0, 0, 10, 1, true, false));
        Assert.False(scheduler.ShouldRender(0.05, 0.5f, 0, 0, 10, 1, false, true));
        Assert.True(scheduler.ShouldRender(0.05, 1f, 0, 0, 10, 1, false, true));
        scheduler.MarkRendered(0.05, 1f, 0, 0);
        Assert.False(scheduler.ShouldRender(0.1, 1f, 0, 0, 10, 1, false, true));
        Assert.True(scheduler.ShouldRender(0.151, 1f, 0, 0, 10, 1, false, true));
    }

    private static string[] VanillaSplit(string source)
    {
        string line = source;
        var values = new List<string>();
        do
        {
            if (line.StartsWith("\"", StringComparison.Ordinal))
            {
                line = line.Substring(1);
                int startIndex = line.IndexOf('"');
                while (line.IndexOf("\"", startIndex, StringComparison.Ordinal) ==
                       line.IndexOf("\"\"", startIndex, StringComparison.Ordinal))
                {
                    startIndex = line.IndexOf("\"\"", startIndex, StringComparison.Ordinal) + 2;
                }
                startIndex = line.IndexOf('"', startIndex);
                values.Add(line.Substring(0, startIndex));
                line = line.Substring(startIndex + 2);
            }
            else
            {
                values.Add(line.Substring(0, Math.Max(line.IndexOf(','), 0)));
                line = line.Substring(line.IndexOf(',') + 1);
            }
        }
        while (line.IndexOf(',') != -1);
        values.Add(line);
        return values.ToArray();
    }
}
