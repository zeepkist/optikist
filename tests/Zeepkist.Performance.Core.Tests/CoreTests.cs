using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class CoreTests
{
    [Fact]
    public void FastGameLoadDefaultsOnAndKeepsLevelBatchingIndependent()
    {
        var options = new PerformanceOptions();

        Assert.True(options.EnableFastGameLoad);
        Assert.True(options.EnableLevelLoadBatching);
        Assert.Equal(50, options.LevelLoadBudgetMs);
    }

    [Fact]
    public void FastGameLoadOptionLatchesUntilNextLaunch()
    {
        var latch = new LaunchOptionLatch();
        Assert.True(latch.Latch(true));
        Assert.True(latch.Latch(false));
        latch.Reset();
        Assert.False(latch.Latch(false));
    }

    [Fact]
    public void LegacyLoadingControlsAreRemovedFromOptionsContract()
    {
        Assert.Null(typeof(PerformanceOptions).GetField("EnableMetadataCache"));
        Assert.Null(typeof(PerformanceOptions).GetField("EnableFastLegacyCsvParser"));
    }

    [Fact]
    public void FastLoadProgressIsMonotonicAndMovesAtMostFivePercentPerFrame()
    {
        var progress = new FastLoadProgressTracker();
        Assert.Equal(0.20f, progress.Report(FastLoadStage.CatalogAcquisition, 5, 10), 3);

        float previous = 0f;
        for (int frame = 0; frame < 20; frame++)
        {
            float current = progress.AdvanceFrame();
            Assert.InRange(current - previous, 0f, 0.05001f);
            previous = current;
        }

        progress.Report(FastLoadStage.Discovery, 0, 1);
        Assert.Equal(0.20f, progress.Target, 3);
        Assert.Equal(0.20f, progress.Displayed, 3);
    }

    [Fact]
    public void FastLoadZeroWorkStageCompletesItsRange()
    {
        var progress = new FastLoadProgressTracker();
        Assert.Equal(0.05f, progress.Report(FastLoadStage.Discovery, 0, 0), 3);
        Assert.Empty(FastLoadProgressTracker.FormatCount("Scanning files", 0, 0));
        Assert.Equal("Scanning files (3/8)", FastLoadProgressTracker.FormatCount("Scanning files", 3, 8));
    }

    [Fact]
    public void FastLoadProgressCanResetForAnotherLaunch()
    {
        var progress = new FastLoadProgressTracker();
        progress.Complete();
        progress.AdvanceFrame();

        progress.Reset();

        Assert.Equal(0f, progress.Target);
        Assert.Equal(0f, progress.Displayed);
        Assert.Equal(250, FastLoadProgressTracker.ScaleSegment(200, 300, 1, 2));
        Assert.Equal(300, FastLoadProgressTracker.ScaleSegment(200, 300, 0, 0));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(64, 2)]
    public void ParserWorkerCountIsBounded(int processors, int expected)
        => Assert.Equal(expected, FastGameLoadPolicy.ParserWorkerCount(processors));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(49, 1)]
    [InlineData(50, 1)]
    [InlineData(51, 2)]
    [InlineData(1000, 20)]
    public void SteamItemsUseFiftyItemBatches(int items, int expected)
        => Assert.Equal(expected, FastGameLoadPolicy.BatchCount(items, 50));

    [Fact]
    public void ParallelResultsRestoreFilesystemSequence()
    {
        var completed = new[]
        {
            new SequencedValue<string>(2, "third"),
            new SequencedValue<string>(0, "first"),
            new SequencedValue<string>(1, "second"),
        };

        Assert.Equal(new[] { "first", "second", "third" }, FastGameLoadPolicy.RestoreSequence(completed));
    }

    [Fact]
    public void CameraOriginRacerReflectionsDefaultOn()
        => Assert.True(new PerformanceOptions().EnableCameraOriginRacerReflections);

    [Fact]
    public void ReflectionRateMatchesRuntimeDefaultWithoutChangingSavedValues()
    {
        Assert.Equal(60, new PerformanceOptions().RealtimeProbeUpdatesPerSecond);
        var options = new PerformanceOptions { RealtimeProbeUpdatesPerSecond = 10 };
        options.Normalize();
        Assert.Equal(10, options.RealtimeProbeUpdatesPerSecond);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    public void ProxySynchronizationTracksCaptureLifetime(bool throttling, bool due, bool inFlight, bool expected)
        => Assert.Equal(expected, ReflectionCapturePolicy.ShouldSynchronizeProxies(throttling, due, inFlight));

    [Theory]
    [InlineData(true, true, true, false, true, true, true)]
    [InlineData(false, true, true, false, true, true, false)]
    [InlineData(true, false, true, false, true, true, false)]
    [InlineData(true, true, false, false, true, true, false)]
    [InlineData(true, true, true, true, true, true, false)]
    [InlineData(true, true, true, false, false, true, false)]
    [InlineData(true, true, true, false, true, false, false)]
    public void CameraFollowerRequiresEveryGuard(
        bool pluginEnabled,
        bool optionEnabled,
        bool realtimeReflectionsEnabled,
        bool splitScreen,
        bool probeActive,
        bool activeCameraAvailable,
        bool expected)
        => Assert.Equal(expected, ReflectionCapturePolicy.ShouldFollowCamera(
            pluginEnabled,
            optionEnabled,
            realtimeReflectionsEnabled,
            splitScreen,
            probeActive,
            activeCameraAvailable));

    [Theory]
    [InlineData(false, false, true, ReflectionCaptureSubjectKind.LocalPlayer)]
    [InlineData(false, true, true, ReflectionCaptureSubjectKind.LocalPlayer)]
    [InlineData(true, false, true, ReflectionCaptureSubjectKind.LocalPlayer)]
    [InlineData(true, true, true, ReflectionCaptureSubjectKind.SpectatedGhost)]
    [InlineData(true, true, false, ReflectionCaptureSubjectKind.SpectatedGhost)]
    [InlineData(false, true, false, ReflectionCaptureSubjectKind.None)]
    [InlineData(true, false, false, ReflectionCaptureSubjectKind.None)]
    public void ReflectionSubjectSelectionUsesSpectatedGhostOnlyInPhotoMode(
        bool photoMode,
        bool spectatedGhostAvailable,
        bool localPlayerAvailable,
        ReflectionCaptureSubjectKind expected)
        => Assert.Equal(expected, ReflectionCapturePolicy.SelectSubject(
            photoMode,
            spectatedGhostAvailable,
            localPlayerAvailable));

    [Theory]
    [InlineData(false, false, ReflectionTimeSlicingPolicy.Original)]
    [InlineData(false, true, ReflectionTimeSlicingPolicy.IndividualFaces)]
    [InlineData(true, false, ReflectionTimeSlicingPolicy.AllFacesAtOnce)]
    [InlineData(true, true, ReflectionTimeSlicingPolicy.AllFacesAtOnce)]
    public void CameraFollowingTakesTimeSlicingPrecedence(
        bool cameraFollowing,
        bool scriptedProbeTimeSlicing,
        ReflectionTimeSlicingPolicy expected)
        => Assert.Equal(expected, ReflectionCapturePolicy.SelectTimeSlicing(
            cameraFollowing,
            scriptedProbeTimeSlicing));

    [Fact]
    public void SafeProxyLayerSelectionRejectsEveryOccupiedInput()
    {
        var occupied = new bool[32];
        occupied[28] = true;

        int result = ReflectionCapturePolicy.SelectSafeProxyLayer(
            1 << 25,
            1 << 26,
            1 << 27,
            occupied);

        Assert.Equal(29, result);
    }

    [Fact]
    public void SafeProxyLayerSelectionReturnsMinusOneWhenNoLayerRemains()
    {
        var occupied = new bool[32];
        for (int layer = ReflectionCapturePolicy.FirstProxyLayer;
             layer <= ReflectionCapturePolicy.LastProxyLayer;
             layer++)
        {
            occupied[layer] = true;
        }

        Assert.Equal(-1, ReflectionCapturePolicy.SelectSafeProxyLayer(0, 0, 0, occupied));
    }

    [Fact]
    public void ProxyMaskInsertionAndRemovalPreserveUnrelatedBits()
    {
        int original = (1 << 2) | (1 << 18);
        int withProxy = ReflectionCapturePolicy.AddLayerToMask(original, 31);

        Assert.Equal(original | unchecked((int)0x80000000), withProxy);
        Assert.Equal(original, ReflectionCapturePolicy.RemoveLayerFromMask(withProxy, 31));
        Assert.Equal(original, ReflectionCapturePolicy.AddLayerToMask(original, 24));
        Assert.Equal(original, ReflectionCapturePolicy.RemoveLayerFromMask(original, 32));
    }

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
            MaxCustomDirectLights = -1,
            MaxCustomVolumetricLights = 999,
            CustomLightShadowFaceBudget = 999,
        };

        options.Normalize();

        Assert.Equal(1, options.LevelLoadBudgetMs);
        Assert.Equal(30, options.DistantWheelRaycastInterval);
        Assert.Equal(1, options.RealtimeProbeUpdatesPerSecond);
        Assert.Equal(100f, options.RealtimeProbeMovementThreshold);
        Assert.Equal(2048, options.ReflectedSkyCubemapResolution);
        Assert.Equal(0, options.MaxCustomDirectLights);
        Assert.Equal(128, options.MaxCustomVolumetricLights);
        Assert.Equal(384, options.CustomLightShadowFaceBudget);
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

    [Theory]
    [InlineData(true, true, true, true, true, true, true)]
    [InlineData(false, true, true, false, false, false, false)]
    [InlineData(true, false, true, true, true, false, false)]
    [InlineData(true, true, false, true, false, true, false)]
    public void EffectiveLightStateAppliesIndependentBudgetPermits(
        bool directBudget,
        bool volumetricBudget,
        bool shadowBudget,
        bool expectedUnity,
        bool expectedUnityShadows,
        bool expectedVolumetric,
        bool expectedVolumetricShadows)
    {
        EffectiveLightState result = LightStateEvaluator.Evaluate(new LightStateInputs(
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            directBudget,
            volumetricBudget,
            shadowBudget));

        Assert.Equal(expectedUnity, result.UnityEnabled);
        Assert.Equal(expectedUnityShadows, result.UnityShadows);
        Assert.Equal(expectedVolumetric, result.VolumetricEnabled);
        Assert.Equal(expectedVolumetricShadows, result.VolumetricShadows);
    }

    [Fact]
    public void CustomLightSelectorEnforcesDirectAndVolumetricCaps()
    {
        var candidates = Enumerable.Range(1, 64)
            .Select(id => Candidate(id, 1000f - id))
            .ToList();
        var direct = new HashSet<int>();
        var volumetric = new HashSet<int>();
        var shadows = new HashSet<int>();

        CustomLightBudgetSelector.Select(candidates, 48, 12, 0, direct, volumetric, shadows);

        Assert.Equal(48, direct.Count);
        Assert.Equal(12, volumetric.Count);
        Assert.Empty(shadows);
        Assert.All(volumetric, id => Assert.Contains(id, direct));
        Assert.Equal(Enumerable.Range(1, 48), direct.OrderBy(id => id));
        Assert.Equal(Enumerable.Range(1, 12), volumetric.OrderBy(id => id));
    }

    [Fact]
    public void CustomLightSelectorExcludesIneligibleCandidatesAndSupportsZeroCaps()
    {
        var candidates = new List<CustomLightBudgetCandidate>
        {
            Candidate(1, 100f, directEligible: false),
            Candidate(2, 90f),
        };
        var direct = new HashSet<int>();
        var volumetric = new HashSet<int>();
        var shadows = new HashSet<int>();

        CustomLightBudgetSelector.Select(candidates, 1, 1, 1, direct, volumetric, shadows);
        Assert.DoesNotContain(1, direct);
        Assert.Contains(2, direct);

        CustomLightBudgetSelector.Select(candidates, 0, 0, 0, direct, volumetric, shadows);
        Assert.Empty(direct);
        Assert.Empty(volumetric);
        Assert.Empty(shadows);
    }

    [Fact]
    public void CustomLightSelectorUsesStableIdForEqualScores()
    {
        var candidates = new List<CustomLightBudgetCandidate>
        {
            Candidate(9, 100f),
            Candidate(3, 100f),
        };
        var direct = new HashSet<int>();
        var volumetric = new HashSet<int>();
        var shadows = new HashSet<int>();

        CustomLightBudgetSelector.Select(candidates, 1, 0, 0, direct, volumetric, shadows);

        Assert.Equal(new[] { 3 }, direct);
    }

    [Fact]
    public void CustomLightSelectorRetentionRequiresFifteenPercentReplacementMargin()
    {
        var candidates = new List<CustomLightBudgetCandidate>
        {
            Candidate(1, 100f),
            Candidate(2, 90f, retainDirect: true),
        };
        var direct = new HashSet<int>();
        var volumetric = new HashSet<int>();
        var shadows = new HashSet<int>();

        CustomLightBudgetSelector.Select(candidates, 1, 0, 0, direct, volumetric, shadows);

        Assert.Equal(new[] { 2 }, direct);
    }

    [Fact]
    public void CustomLightSelectorAccountsForPointAndSpotShadowFaces()
    {
        var candidates = new List<CustomLightBudgetCandidate>
        {
            Candidate(1, 100f, shadowFaceCost: 6),
            Candidate(2, 90f, shadowFaceCost: 6),
            Candidate(3, 80f, shadowFaceCost: 1),
            Candidate(4, 70f, shadowFaceCost: 1),
        };
        var direct = new HashSet<int>();
        var volumetric = new HashSet<int>();
        var shadows = new HashSet<int>();

        CustomLightBudgetSelector.Select(candidates, 4, 0, 7, direct, volumetric, shadows);

        Assert.Equal(new[] { 1, 3 }, shadows.OrderBy(id => id));
        Assert.Equal(7, candidates.Where(candidate => shadows.Contains(candidate.Id)).Sum(candidate => candidate.ShadowFaceCost));
    }

    [Fact]
    public void CustomLightInfluenceUsesMaximumCameraScore()
    {
        float distantCamera = CustomLightBudgetSelector.CalculateInfluenceScore(1f, 10f, 20f);
        float nearCamera = CustomLightBudgetSelector.CalculateInfluenceScore(1f, 10f, 5f);

        Assert.Equal(0.25f, distantCamera);
        Assert.Equal(4f, nearCamera);
        Assert.Equal(nearCamera, CustomLightBudgetSelector.MaxScore(distantCamera, nearCamera));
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

    [Fact]
    public void ReflectionSuppressionLeasesAreReferenceCountedAndIdempotentlyReleased()
    {
        var registry = new SuppressionLeaseRegistry();

        Assert.True(registry.Acquire("dxr"));
        Assert.False(registry.Acquire("dxr"));
        Assert.False(registry.Acquire("other"));
        Assert.True(registry.IsActive);
        Assert.False(registry.Release("dxr"));
        Assert.False(registry.Release("missing"));
        Assert.False(registry.Release("dxr"));
        Assert.True(registry.Release("other"));
        Assert.False(registry.IsActive);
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

    private static CustomLightBudgetCandidate Candidate(
        int id,
        float score,
        bool directEligible = true,
        bool volumetricEligible = true,
        bool shadowEligible = true,
        int shadowFaceCost = 1,
        bool retainDirect = false,
        bool retainVolumetric = false,
        bool retainShadow = false)
        => new CustomLightBudgetCandidate(
            id,
            score,
            directEligible,
            volumetricEligible,
            shadowEligible,
            shadowFaceCost,
            retainDirect,
            retainVolumetric,
            retainShadow);
}
