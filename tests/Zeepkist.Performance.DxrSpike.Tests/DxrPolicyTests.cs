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

    [Theory]
    [InlineData("Composite", DxrDebugView.Composite)]
    [InlineData("dxronly", DxrDebugView.DxrOnly)]
    [InlineData("DXR Only", DxrDebugView.DxrOnly)]
    [InlineData("HITMASK", DxrDebugView.HitMask)]
    [InlineData("Hit Mask", DxrDebugView.HitMask)]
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
