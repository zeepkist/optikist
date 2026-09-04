using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike.Tests;

public sealed class DxrPolicyTests
{
    [Theory]
    [InlineData(0.1f, 0.25f)]
    [InlineData(0.3f, 0.25f)]
    [InlineData(0.49f, 0.5f)]
    [InlineData(0.8f, 1f)]
    [InlineData(4f, 1f)]
    public void OptionsNormalizeRenderScale(float input, float expected)
    {
        var options = new DxrOptions { RenderScale = input };

        options.Normalize();

        Assert.Equal(expected, options.RenderScale);
    }

    [Fact]
    public void OptionsClampBoundsAndRecenterToHalfRadius()
    {
        var options = new DxrOptions
        {
            MaxRayDistance = 500f,
            SmoothnessThreshold = -1f,
            GeometryRadius = 40f,
            GeometryRecenterDistance = 100f,
            MaxTracedTriangles = 10,
        };

        options.Normalize();

        Assert.Equal(256f, options.MaxRayDistance);
        Assert.Equal(0.5f, options.SmoothnessThreshold);
        Assert.Equal(40f, options.GeometryRadius);
        Assert.Equal(20f, options.GeometryRecenterDistance);
        Assert.Equal(100_000, options.MaxTracedTriangles);
    }

    [Fact]
    public void OptionsNormalizeIndependentFeatureBudgets()
    {
        var options = new DxrOptions
        {
            ShadowRenderScale = 0.74f,
            VolumetricRenderScale = 0.1f,
            MaxReflectedRemoteRacers = 100,
            MaxDynamicRenderers = -1,
            MaxDynamicTriangles = 20_000_000,
            MaxLocalShadowLights = 20,
            MaxVolumetricLocalLights = -1,
        };

        options.Normalize();

        Assert.Equal(0.5f, options.ShadowRenderScale);
        Assert.Equal(0.25f, options.VolumetricRenderScale);
        Assert.Equal(63, options.MaxReflectedRemoteRacers);
        Assert.Equal(0, options.MaxDynamicRenderers);
        Assert.Equal(10_000_000, options.MaxDynamicTriangles);
        Assert.Equal(16, options.MaxLocalShadowLights);
        Assert.Equal(0, options.MaxVolumetricLocalLights);
    }

    [Fact]
    public void ReflectionsRemainDefaultFeatureBehindMasterGate()
    {
        var options = new DxrOptions();

        Assert.False(options.Enabled);
        Assert.True(options.EnableReflections);
        Assert.True(options.AnyFeatureEnabled);
        Assert.False(options.EnableDxrSunShadows);
        Assert.False(options.EnableDxrLocalShadows);
        Assert.False(options.EnableDxrVolumetricLighting);
    }

    [Fact]
    public void EffectsCanBeEnabledIndependently()
    {
        var options = new DxrOptions { EnableReflections = false };

        Assert.False(options.AnyFeatureEnabled);
        options.EnableDxrSunShadows = true;
        Assert.True(options.AnyFeatureEnabled);
        options.EnableDxrSunShadows = false;
        options.EnableDxrLocalShadows = true;
        Assert.True(options.AnyFeatureEnabled);
        options.EnableDxrLocalShadows = false;
        options.EnableDxrVolumetricLighting = true;
        Assert.True(options.AnyFeatureEnabled);
    }

    [Theory]
    [InlineData("Composite", DxrDebugView.Composite)]
    [InlineData("dxronly", DxrDebugView.DxrOnly)]
    [InlineData("DXR Only", DxrDebugView.DxrOnly)]
    [InlineData("HITMASK", DxrDebugView.HitMask)]
    [InlineData("Hit Mask", DxrDebugView.HitMask)]
    [InlineData("Shadow Visibility", DxrDebugView.ShadowVisibility)]
    [InlineData("Volumetrics", DxrDebugView.Volumetrics)]
    [InlineData("Dynamic Geometry", DxrDebugView.DynamicGeometry)]
    public void DebugViewParsingIsCaseInsensitive(string value, DxrDebugView expected)
    {
        Assert.True(DxrOptions.TryParseDebugView(value, out DxrDebugView actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CapabilityAcceptsSupportedSingleDeferredCamera()
    {
        var input = new DxrCapabilityInput(true, true, true, true, true, 1, true);

        Assert.Equal(DxrCapabilityFailure.None, DxrCapability.Evaluate(input));
    }

    [Theory]
    [InlineData(false, true, true, true, true, 1, true, DxrCapabilityFailure.Disabled)]
    [InlineData(true, false, true, true, true, 1, true, DxrCapabilityFailure.UnsupportedScene)]
    [InlineData(true, true, false, true, true, 1, true, DxrCapabilityFailure.UnsupportedPlatform)]
    [InlineData(true, true, true, false, true, 1, true, DxrCapabilityFailure.NotDirect3D12)]
    [InlineData(true, true, true, true, false, 1, true, DxrCapabilityFailure.RayTracingUnavailable)]
    [InlineData(true, true, true, true, true, 0, true, DxrCapabilityFailure.NoCamera)]
    [InlineData(true, true, true, true, true, 2, true, DxrCapabilityFailure.SplitScreen)]
    [InlineData(true, true, true, true, true, 1, false, DxrCapabilityFailure.NotDeferred)]
    public void CapabilityReportsFirstGuardFailure(
        bool enabled,
        bool scene,
        bool platform,
        bool d3d12,
        bool rayTracing,
        int cameras,
        bool deferred,
        DxrCapabilityFailure expected)
    {
        var input = new DxrCapabilityInput(enabled, scene, platform, d3d12, rayTracing, cameras, deferred);

        Assert.Equal(expected, DxrCapability.Evaluate(input));
    }

    [Fact]
    public void GeometryEligibilityRequiresStaticOpaqueMeshRenderer()
    {
        var eligible = new DxrGeometryEligibilityInput(true, true, true, true, true, false, false, false, false);
        var dynamicBody = new DxrGeometryEligibilityInput(true, true, true, true, true, false, false, true, false);
        var transparent = new DxrGeometryEligibilityInput(true, true, true, true, false, false, false, false, false);

        Assert.True(DxrGeometryEligibility.IsEligible(eligible));
        Assert.False(DxrGeometryEligibility.IsEligible(dynamicBody));
        Assert.False(DxrGeometryEligibility.IsEligible(transparent));
    }

    [Fact]
    public void GeometrySelectorUsesDistanceThenStableInstanceId()
    {
        var candidates = new List<DxrGeometryCandidate>
        {
            new DxrGeometryCandidate(9, 4f, 10),
            new DxrGeometryCandidate(5, 4f, 10),
            new DxrGeometryCandidate(1, 1f, 10),
        };
        var selected = new List<int>();

        int triangles = DxrGeometrySelector.Select(candidates, 10f, 30, selected);

        Assert.Equal(30, triangles);
        Assert.Equal(new[] { 1, 5, 9 }, selected);
    }

    [Fact]
    public void GeometrySelectorSkipsOutsideRadiusAndOverBudgetCandidates()
    {
        var candidates = new List<DxrGeometryCandidate>
        {
            new DxrGeometryCandidate(1, 1f, 80),
            new DxrGeometryCandidate(2, 2f, 120),
            new DxrGeometryCandidate(3, 3f, 20),
            new DxrGeometryCandidate(4, 101f, 1),
        };
        var selected = new List<int>();

        int triangles = DxrGeometrySelector.Select(candidates, 10f, 100, selected);

        Assert.Equal(100, triangles);
        Assert.Equal(new[] { 1, 3 }, selected);
    }

    [Fact]
    public void RecenterSchedulerRequiresDistanceAndMinimumInterval()
    {
        var scheduler = new DxrRecenterScheduler(2d);
        var origin = new DxrPoint(0, 0, 0);

        Assert.True(scheduler.ShouldRecenter(origin, 10f, 0d));
        scheduler.MarkBuilt(origin, 0d);
        Assert.False(scheduler.ShouldRecenter(new DxrPoint(20, 0, 0), 10f, 1d));
        Assert.False(scheduler.ShouldRecenter(new DxrPoint(9, 0, 0), 10f, 2d));
        Assert.True(scheduler.ShouldRecenter(new DxrPoint(10, 0, 0), 10f, 2d));
    }

    [Fact]
    public void MaterialPolicyClampsApproximationValues()
    {
        DxrMaterialValues result = DxrMaterialPolicy.Map(new DxrMaterialInput(true, 2f, -1f, -4f));

        Assert.True(result.UseTexture);
        Assert.Equal(1f, result.Metallic);
        Assert.Equal(0f, result.Smoothness);
        Assert.Equal(0f, result.EmissionStrength);
    }

    [Theory]
    [InlineData(false, false, false, true, DxrSurfaceKind.Unsupported)]
    [InlineData(true, true, false, true, DxrSurfaceKind.Unsupported)]
    [InlineData(true, false, true, false, DxrSurfaceKind.Cutout)]
    [InlineData(true, false, false, true, DxrSurfaceKind.Opaque)]
    [InlineData(true, false, false, false, DxrSurfaceKind.Unsupported)]
    public void SurfacePolicySeparatesOpaqueCutoutAndBlended(
        bool valid,
        bool blend,
        bool cutout,
        bool opaque,
        DxrSurfaceKind expected)
    {
        Assert.Equal(expected, DxrSurfacePolicy.Classify(valid, blend, cutout, opaque));
    }

    [Fact]
    public void DynamicSelectorUsesVisibilityHysteresisAndStableId()
    {
        var candidates = new List<DxrDynamicCandidate>
        {
            new DxrDynamicCandidate(9, 4f, 10, false, false),
            new DxrDynamicCandidate(8, 4f, 10, true, false),
            new DxrDynamicCandidate(7, 4f, 10, true, true),
            new DxrDynamicCandidate(6, 4f, 10, true, true),
        };
        var selected = new List<int>();

        int triangles = DxrDynamicSelector.Select(candidates, 3, 30, selected);

        Assert.Equal(30, triangles);
        Assert.Equal(new[] { 6, 7, 8 }, selected);
    }

    [Fact]
    public void DynamicSelectorHonorsZeroAndTriangleBudgets()
    {
        var candidates = new List<DxrDynamicCandidate>
        {
            new DxrDynamicCandidate(1, 1f, 80, true, false),
            new DxrDynamicCandidate(2, 2f, 30, true, false),
            new DxrDynamicCandidate(3, 3f, 20, true, false),
        };
        var selected = new List<int>();

        Assert.Equal(0, DxrDynamicSelector.Select(candidates, 0, 100, selected));
        Assert.Empty(selected);
        Assert.Equal(100, DxrDynamicSelector.Select(candidates, 3, 100, selected));
        Assert.Equal(new[] { 1, 3 }, selected);
    }

    [Fact]
    public void LightSelectorAppliesRetentionThenStableTieBreak()
    {
        var retained = new DxrLightCandidate(9, 1f, true);
        var newLight = new DxrLightCandidate(1, 1.1f, false);
        var stableLeft = new DxrLightCandidate(2, 1f, false);
        var stableRight = new DxrLightCandidate(3, 1f, false);

        Assert.True(DxrLightSelector.Compare(retained, newLight) < 0);
        Assert.True(DxrLightSelector.Compare(stableLeft, stableRight) < 0);
    }

    [Theory]
    [InlineData(true, false, false, false, false, 0f, 0f, true)]
    [InlineData(false, false, false, false, false, 15.9f, 0f, false)]
    [InlineData(false, false, false, false, false, 16f, 0f, true)]
    [InlineData(false, false, false, false, false, 0f, 25f, true)]
    public void HistoryPolicyResetsOnOwnershipOrCameraCuts(
        bool cameraChanged,
        bool resolutionChanged,
        bool settingsChanged,
        bool sceneChanged,
        bool geometryChanged,
        float translationSquared,
        float rotationDegrees,
        bool expected)
    {
        Assert.Equal(expected, DxrHistoryPolicy.ShouldReset(
            cameraChanged,
            resolutionChanged,
            settingsChanged,
            sceneChanged,
            geometryChanged,
            translationSquared,
            4f,
            rotationDegrees,
            25f));
    }

    [Fact]
    public void OwnedStateCapturesOnceAndReleasesExactValue()
    {
        var state = new DxrOwnedState<string>();

        Assert.True(state.TryCapture("original"));
        Assert.False(state.TryCapture("replacement"));
        Assert.True(state.TryRelease(out string value));
        Assert.Equal("original", value);
        Assert.False(state.HasValue);
        Assert.False(state.TryRelease(out _));
    }
}
