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
            GiProbeCountX = 100,
            GiProbeCountY = 1,
            GiProbeCountZ = 2,
            GiProbeSpacing = 1f,
            GiRaysPerProbe = 500,
            GiProbesPerFrame = 50_000,
            MaxGiLocalLights = 30,
            GiMaxRayDistance = 1f,
            GiIntensity = 8f,
            GiHysteresis = 2f,
            GiNormalBias = -1f,
            GiViewBias = 4f,
        };

        options.Normalize();

        Assert.Equal(0.5f, options.ShadowRenderScale);
        Assert.Equal(0.25f, options.VolumetricRenderScale);
        Assert.Equal(63, options.MaxReflectedRemoteRacers);
        Assert.Equal(0, options.MaxDynamicRenderers);
        Assert.Equal(10_000_000, options.MaxDynamicTriangles);
        Assert.Equal(16, options.MaxLocalShadowLights);
        Assert.Equal(0, options.MaxVolumetricLocalLights);
        Assert.Equal(32, options.GiProbeCountX);
        Assert.Equal(2, options.GiProbeCountY);
        Assert.Equal(4, options.GiProbeCountZ);
        Assert.Equal(2f, options.GiProbeSpacing);
        Assert.Equal(256, options.GiRaysPerProbe);
        Assert.Equal(256, options.GiProbesPerFrame);
        Assert.Equal(16, options.MaxGiLocalLights);
        Assert.Equal(2f, options.GiMaxRayDistance);
        Assert.Equal(4f, options.GiIntensity);
        Assert.Equal(0.99f, options.GiHysteresis);
        Assert.Equal(0f, options.GiNormalBias);
        Assert.Equal(2f, options.GiViewBias);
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
        Assert.False(options.EnableDxrGlobalIllumination);
    }

    [Fact]
    public void LegacyProbeReplacementCannotDisableExclusiveTakeover()
    {
        var options = new DxrOptions { ReplaceRealtimeProbe = false };

        options.Normalize();

        Assert.True(options.ReplaceRealtimeProbe);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void CameraFrameDetectsRenderTexturePath(bool targetTexture, bool forced, bool expected)
        => Assert.Equal(expected, DxrCameraFramePolicy.RendersIntoTexture(targetTexture, forced));

    [Fact]
    public void CameraFrameRejectsStaleActiveCameraFrameAndDimensions()
    {
        Assert.True(DxrCameraFramePolicy.IsCurrentCamera(7, 7, 7, 1));
        Assert.False(DxrCameraFramePolicy.IsCurrentCamera(7, 8, 8, 1));
        Assert.False(DxrCameraFramePolicy.IsCurrentCamera(7, 7, 9, 1));
        Assert.False(DxrCameraFramePolicy.IsCurrentCamera(7, 7, 7, 2));
        Assert.True(DxrCameraFramePolicy.IsCurrentFrame(10, 10, 1920, 1080, 1920, 1080));
        Assert.False(DxrCameraFramePolicy.IsCurrentFrame(9, 10, 1920, 1080, 1920, 1080));
        Assert.False(DxrCameraFramePolicy.IsCurrentFrame(10, 10, 1920, 1080, 1280, 720));
    }

    [Fact]
    public void FlyingCameraWinsBeforePlayerManagerReferenceCatchesUp()
    {
        Assert.Equal(42, DxrCameraFramePolicy.SelectAuthority(42, true, 7));
        Assert.Equal(7, DxrCameraFramePolicy.SelectAuthority(42, false, 7));
        Assert.Equal(42, DxrCameraFramePolicy.SelectCallbackAuthority(7, 42, true));
        Assert.Equal(7, DxrCameraFramePolicy.SelectCallbackAuthority(7, 42, false));
    }

    [Theory]
    [InlineData(true, true, true, true, false, true, 42, 42, 1, true)]
    [InlineData(true, true, true, true, false, true, 7, 42, 1, false)]
    [InlineData(true, true, true, true, false, true, 42, 42, 2, false)]
    [InlineData(true, true, false, true, false, true, 42, 42, 1, false)]
    [InlineData(true, true, true, false, false, true, 42, 42, 1, false)]
    [InlineData(true, true, true, true, true, true, 42, 42, 1, false)]
    [InlineData(true, true, true, true, false, false, 42, 42, 1, false)]
    public void GameplayOutputCameraRejectsStaleSplitScreenAndUtilityCameras(
        bool enabled,
        bool active,
        bool gameCamera,
        bool primaryDisplay,
        bool targetTexture,
        bool deferred,
        int callbackId,
        int authorityId,
        int playerCameraCount,
        bool expected)
        => Assert.Equal(expected, DxrCameraFramePolicy.IsGameplayOutputCamera(
            enabled,
            active,
            gameCamera,
            primaryDisplay,
            targetTexture,
            deferred,
            callbackId,
            authorityId,
            playerCameraCount));

    [Fact]
    public void CameraSwitchSuspendsStaleStructureUntilUrgentBuildCompletes()
    {
        Assert.False(DxrCameraFramePolicy.CanRenderGeometry(true, true, true));
        Assert.False(DxrCameraFramePolicy.CanRenderGeometry(false, false, true));
        Assert.False(DxrCameraFramePolicy.CanRenderGeometry(false, true, false));
        Assert.True(DxrCameraFramePolicy.CanRenderGeometry(false, true, true));
    }

    [Fact]
    public void ReflectionInstanceMaskIncludesEveryGeometryClass()
    {
        Assert.Equal(0xffu, DxrCameraFramePolicy.InstanceMask(true));
        Assert.Equal(0u, DxrCameraFramePolicy.InstanceMask(false));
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
        options.EnableDxrVolumetricLighting = false;
        options.EnableDxrGlobalIllumination = true;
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
    [InlineData("Volumetric Density", DxrDebugView.VolumetricDensity)]
    [InlineData("Volumetric Scattering", DxrDebugView.VolumetricScattering)]
    [InlineData("Volumetric Transmittance", DxrDebugView.VolumetricTransmittance)]
    [InlineData("Volumetric Light Selection", DxrDebugView.VolumetricLightSelection)]
    [InlineData("Godray Visibility", DxrDebugView.GodrayVisibility)]
    [InlineData("HX Fallback Reason", DxrDebugView.HxFallbackReason)]
    [InlineData("Global Illumination", DxrDebugView.GlobalIllumination)]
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

    [Theory]
    [InlineData(9.99f, 10f, false)]
    [InlineData(10f, 10f, true)]
    [InlineData(100f, 0f, false)]
    public void RenderViewDiscontinuityUsesRenderedOriginDistance(
        float renderedCameraX,
        float threshold,
        bool expected)
    {
        Assert.Equal(
            expected,
            DxrCameraFramePolicy.IsViewDiscontinuity(
                new DxrPoint(0f, 0f, 0f),
                new DxrPoint(renderedCameraX, 0f, 0f),
                threshold));
    }

    [Fact]
    public void DdgiLayoutAndOriginUseStableCameraCentredGrid()
    {
        var options = new DxrOptions
        {
            GiProbeCountX = 16,
            GiProbeCountY = 8,
            GiProbeCountZ = 16,
            GiProbeSpacing = 8f,
            GiRaysPerProbe = 64,
            GiProbesPerFrame = 256,
        };

        DxrDdgiLayout layout = DxrDdgiPolicy.Layout(options);
        DxrPoint first = DxrDdgiPolicy.SnapOrigin(new DxrPoint(1f, 20f, 1f), layout);
        DxrPoint sameCell = DxrDdgiPolicy.SnapOrigin(new DxrPoint(1.9f, 20f, 1.9f), layout);
        DxrPoint nextCell = DxrDdgiPolicy.SnapOrigin(new DxrPoint(8.1f, 20f, 1f), layout);

        Assert.Equal(2_048, layout.TotalProbes);
        Assert.Equal(128, layout.AtlasWidth);
        Assert.Equal(128, layout.AtlasHeight);
        Assert.True(DxrDdgiPolicy.SameOrigin(first, sameCell));
        Assert.False(DxrDdgiPolicy.SameOrigin(first, nextCell));
    }

    [Fact]
    public void DdgiSchedulerFinishesContiguousSweepBeforeWrapping()
    {
        var scheduler = new DxrDdgiUpdateScheduler();

        DxrDdgiBatch first = scheduler.Next(10, 4);
        DxrDdgiBatch second = scheduler.Next(10, 4);
        DxrDdgiBatch final = scheduler.Next(10, 4);
        DxrDdgiBatch wrapped = scheduler.Next(10, 4);

        Assert.Equal(0, first.StartProbe);
        Assert.Equal(4, first.ProbeCount);
        Assert.False(first.CompletesFirstSweep);
        Assert.Equal(4, second.StartProbe);
        Assert.Equal(4, second.ProbeCount);
        Assert.Equal(8, final.StartProbe);
        Assert.Equal(2, final.ProbeCount);
        Assert.True(final.CompletesFirstSweep);
        Assert.Equal(0, wrapped.StartProbe);
        Assert.False(wrapped.CompletesFirstSweep);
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
    public void SelectedRacerConvertsBlendToOpaqueButPreservesCutout()
    {
        Assert.Equal(DxrSurfaceKind.Opaque, DxrSurfacePolicy.ClassifySelectedRacer(true, false));
        Assert.Equal(DxrSurfaceKind.Cutout, DxrSurfacePolicy.ClassifySelectedRacer(true, true));
        Assert.Equal(DxrSurfaceKind.Unsupported, DxrSurfacePolicy.ClassifySelectedRacer(false, false));
    }

    [Theory]
    [InlineData(true, true, false, false, true, true)]
    [InlineData(true, true, false, false, false, false)]
    [InlineData(false, true, false, true, true, true)]
    [InlineData(false, true, false, false, true, false)]
    [InlineData(true, false, false, true, true, false)]
    [InlineData(true, true, true, true, true, false)]
    public void RacerVisibilityIgnoresOnlySelectedRootState(
        bool selected,
        bool rendererEnabled,
        bool forceOff,
        bool hierarchyActive,
        bool childPathActive,
        bool expected)
        => Assert.Equal(expected, DxrRacerVisibilityPolicy.IsVisible(
            selected, rendererEnabled, forceOff, hierarchyActive, childPathActive));

    [Fact]
    public void RacerSignatureDetectsTargetRepresentationDeathAndCameraModeChanges()
    {
        var original = new DxrRacerSubjectSignature(1, 2, 0, 2, 10, true, false, false);

        Assert.Equal(original, new DxrRacerSubjectSignature(1, 2, 0, 2, 10, true, false, false));
        Assert.NotEqual(original, new DxrRacerSubjectSignature(3, 2, 0, 2, 10, true, false, false));
        Assert.NotEqual(original, new DxrRacerSubjectSignature(1, 4, 0, 2, 10, true, false, false));
        Assert.NotEqual(original, new DxrRacerSubjectSignature(1, 2, 1, 2, 10, true, false, false));
        Assert.NotEqual(original, new DxrRacerSubjectSignature(1, 2, 0, 2, 10, true, true, true));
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

    [Fact]
    public void HxPreflightAcceptsFullySupportedScene()
    {
        var input = new DxrHxPreflightInput(true, true, true, false, false, false, false, false, false, false, false, false);

        Assert.Equal(DxrHxFallbackReason.None, DxrHxPreflight.Evaluate(input));
    }

    [Theory]
    [InlineData(false, true, true, false, false, false, false, false, false, false, false, false, DxrHxFallbackReason.MissingCamera)]
    [InlineData(true, false, true, false, false, false, false, false, false, false, false, false, DxrHxFallbackReason.MissingShaders)]
    [InlineData(true, true, false, false, false, false, false, false, false, false, false, false, DxrHxFallbackReason.MissingHooks)]
    [InlineData(true, true, true, true, false, false, false, false, false, false, false, false, DxrHxFallbackReason.DummyLight)]
    [InlineData(true, true, true, false, true, false, false, false, false, false, false, false, DxrHxFallbackReason.ProjectorLight)]
    [InlineData(true, true, true, false, false, true, false, false, false, false, false, false, DxrHxFallbackReason.AreaLight)]
    [InlineData(true, true, true, false, false, false, true, false, false, false, false, false, DxrHxFallbackReason.DensityVolume)]
    [InlineData(true, true, true, false, false, false, false, true, false, false, false, false, DxrHxFallbackReason.ParticleDensity)]
    [InlineData(true, true, true, false, false, false, false, false, true, false, false, false, DxrHxFallbackReason.VolumetricParticleSystem)]
    [InlineData(true, true, true, false, false, false, false, false, false, true, false, false, DxrHxFallbackReason.Transparency)]
    [InlineData(true, true, true, false, false, false, false, false, false, false, true, false, DxrHxFallbackReason.UnsupportedCookie)]
    [InlineData(true, true, true, false, false, false, false, false, false, false, false, true, DxrHxFallbackReason.UnknownLightType)]
    public void HxPreflightReportsAtomicFallbackReason(
        bool camera,
        bool shaders,
        bool hooks,
        bool dummy,
        bool projector,
        bool area,
        bool density,
        bool particleDensity,
        bool particles,
        bool transparency,
        bool unsupportedCookie,
        bool unknown,
        DxrHxFallbackReason expected)
    {
        var input = new DxrHxPreflightInput(
            camera,
            shaders,
            hooks,
            dummy,
            projector,
            area,
            density,
            particleDensity,
            particles,
            transparency,
            unsupportedCookie,
            unknown);

        Assert.Equal(expected, DxrHxPreflight.Evaluate(input));
    }

    [Fact]
    public void HxTakeoverWarmsThenOwnsAtValidFrameBoundary()
    {
        Assert.Equal(
            DxrHxTakeoverStage.Warming,
            DxrHxTakeoverPolicy.Next(
                DxrHxTakeoverStage.Vanilla,
                true,
                DxrHxFallbackReason.None,
                false));
        Assert.Equal(
            DxrHxTakeoverStage.Owned,
            DxrHxTakeoverPolicy.Next(
                DxrHxTakeoverStage.Warming,
                true,
                DxrHxFallbackReason.None,
                true));
    }

    [Theory]
    [InlineData(false, DxrHxFallbackReason.None)]
    [InlineData(true, DxrHxFallbackReason.DensityVolume)]
    public void HxTakeoverReturnsToVanillaOnDisableOrFallback(
        bool requested,
        DxrHxFallbackReason reason)
    {
        Assert.Equal(
            DxrHxTakeoverStage.Vanilla,
            DxrHxTakeoverPolicy.Next(DxrHxTakeoverStage.Owned, requested, reason, true));
    }

    [Fact]
    public void HxCustomOverrideUsesLightValueOnlyWhenEnabled()
    {
        Assert.Equal(3f, new DxrHxOverride<float>(false, 3f, 9f).Effective);
        Assert.Equal(9f, new DxrHxOverride<float>(true, 3f, 9f).Effective);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void HxEffectiveStateRequiresEveryVolumetricPermit(bool budget, bool expected)
    {
        DxrHxLightState result = DxrHxLightStatePolicy.Evaluate(new DxrHxLightStateInput(
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            budget,
            true,
            true,
            true,
            true));

        Assert.Equal(expected, result.VolumetricEnabled);
        Assert.Equal(expected, result.ShadowsEnabled);
    }

    [Fact]
    public void HxShadowsCanDisableWithoutDisablingScattering()
    {
        DxrHxLightState result = DxrHxLightStatePolicy.Evaluate(new DxrHxLightStateInput(
            true, true, true, true, true, true, true, true, true, false, true, true));

        Assert.True(result.VolumetricEnabled);
        Assert.False(result.ShadowsEnabled);
    }

    [Theory]
    [InlineData(false, true, true, false, false, DxrCelestialKind.BrightSun)]
    [InlineData(false, true, false, false, false, DxrCelestialKind.Sun)]
    [InlineData(true, false, false, true, true, DxrCelestialKind.BloodMoon)]
    [InlineData(true, false, false, true, false, DxrCelestialKind.Moon)]
    [InlineData(true, true, true, false, false, DxrCelestialKind.None)]
    public void CelestialSelectionUsesDayNightPriority(
        bool night,
        bool sun,
        bool brightSun,
        bool moon,
        bool bloodMoon,
        DxrCelestialKind expected)
    {
        Assert.Equal(expected, DxrCelestialPolicy.Select(night, sun, brightSun, moon, bloodMoon));
    }
}
