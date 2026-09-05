using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class DynamicOcclusionTests
{
    [Fact]
    public void AssetBundleHeaderReadsUnityVersion()
    {
        using var stream = new MemoryStream(BuildBundleHeader("2021.3.10f1"));
        Assert.Equal("2021.3.10f1", UnityAssetBundleHeader.ReadUnityVersion(stream));
    }

    [Fact]
    public void AssetBundleVersionRequiresExactRuntimeMatch()
    {
        Assert.True(UnityAssetBundleHeader.IsExactRuntimeMatch("2021.3.10f1", "2021.3.10f1"));
        Assert.False(UnityAssetBundleHeader.IsExactRuntimeMatch("2021.3.21f1", "2021.3.10f1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-asset-bundle")]
    public void AssetBundleHeaderRejectsInvalidData(string value)
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(value));
        Assert.Throws<InvalidDataException>(() => UnityAssetBundleHeader.ReadUnityVersion(stream));
    }

    [Fact]
    public void DefaultsAreConservativeAndDisabled()
    {
        var options = new PerformanceOptions();
        Assert.False(options.EnableDynamicOcclusionCulling);
        Assert.Equal(512, options.DynamicOcclusionDepthResolution);
        Assert.Equal(2048, options.DynamicOcclusionQueriesPerCamera);
        Assert.Equal(2, options.DynamicOcclusionQueryIntervalFrames);
        Assert.Equal(15f, options.DynamicOcclusionMinimumDistance);
    }

    [Theory]
    [InlineData(0, 256)]
    [InlineData(384, 256)]
    [InlineData(385, 512)]
    [InlineData(768, 512)]
    [InlineData(769, 1024)]
    [InlineData(int.MaxValue, 1024)]
    public void ResolutionNormalizesToSupportedValues(int value, int expected)
        => Assert.Equal(expected, PerformanceOptions.NormalizeOcclusionResolution(value));

    [Fact]
    public void OptionsClampQueryIntervalAndDistance()
    {
        var options = new PerformanceOptions
        {
            DynamicOcclusionQueriesPerCamera = 0,
            DynamicOcclusionQueryIntervalFrames = 100,
            DynamicOcclusionMinimumDistance = -1f,
        };
        options.Normalize();
        Assert.Equal(128, options.DynamicOcclusionQueriesPerCamera);
        Assert.Equal(8, options.DynamicOcclusionQueryIntervalFrames);
        Assert.Equal(0f, options.DynamicOcclusionMinimumDistance);

        options.DynamicOcclusionQueriesPerCamera = 9000;
        options.DynamicOcclusionQueryIntervalFrames = 0;
        options.DynamicOcclusionMinimumDistance = 101f;
        options.Normalize();
        Assert.Equal(8192, options.DynamicOcclusionQueriesPerCamera);
        Assert.Equal(1, options.DynamicOcclusionQueryIntervalFrames);
        Assert.Equal(100f, options.DynamicOcclusionMinimumDistance);
    }

    [Fact]
    public void EligibilityRequiresOpaqueMeshAndSafeShadowMode()
    {
        Assert.True(DynamicOcclusionEligibility.IsEligible(Input()));
        Assert.True(DynamicOcclusionEligibility.IsEligible(Input(shadowMode: 0)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(meshRenderer: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(active: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(enabled: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(hasMesh: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(hasMaterials: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(opaque: false)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(propertyBlock: true)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(forceOff: true)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(shadowMode: 2)));
        Assert.False(DynamicOcclusionEligibility.IsEligible(Input(shadowMode: 3)));
    }

    [Fact]
    public void MaterialPolicyAcceptsOpaqueAndAlphaTestButRejectsEveryTransparentMode()
    {
        Assert.True(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput()));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(tagEligible: false)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(renderQueue: 3000)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(transparentSurface: true)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(standardBlendMode: 2f)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(alphaBlend: true)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(alphaPremultiply: true)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(sourceBlendOpaque: false)));
        Assert.False(DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(MaterialInput(destinationBlendOpaque: false)));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    public void UnsafeProjectionConditionsStayVisible(
        bool nearCrossing, bool cameraInside, bool projectionFinite)
        => Assert.Equal(
            nearCrossing || cameraInside || !projectionFinite,
            DynamicOcclusionPolicy.MustRemainVisible(nearCrossing, cameraInside, projectionFinite));

    [Fact]
    public void RectangleExpandsTwoPixelsAndClamps()
    {
        var rectangle = new DynamicOcclusionRectangle(1, 2, 510, 511).ExpandAndClamp(2, 512);
        Assert.Equal(0, rectangle.MinimumX);
        Assert.Equal(0, rectangle.MinimumY);
        Assert.Equal(511, rectangle.MaximumX);
        Assert.Equal(511, rectangle.MaximumY);
    }

    [Theory]
    [InlineData(1, 1, 9, 0)]
    [InlineData(2, 1, 9, 1)]
    [InlineData(3, 4, 9, 2)]
    [InlineData(512, 1, 9, 9)]
    [InlineData(4096, 4096, 4, 4)]
    public void MipSelectionCoversRectangle(int width, int height, int maximumMip, int expected)
        => Assert.Equal(expected, DynamicOcclusionPolicy.SelectMip(width, height, maximumMip));

    [Fact]
    public void MaxDepthAndBiasStayConservative()
    {
        Assert.True(DynamicOcclusionPolicy.IsFullyOccluded(9.8f, 10f));
        Assert.False(DynamicOcclusionPolicy.IsFullyOccluded(9.91f, 10f));
        Assert.Equal(0.1f, DynamicOcclusionPolicy.DepthBias(10f));
        Assert.Equal(2f, DynamicOcclusionPolicy.DepthBias(1000f));
        Assert.False(DynamicOcclusionPolicy.IsFullyOccluded(float.NaN, 10f));
        Assert.False(DynamicOcclusionPolicy.IsFullyOccluded(1f, float.PositiveInfinity));
    }

    [Fact]
    public void TwoOccludedResultsConfirmAndOneVisibleReveals()
    {
        DynamicOcclusionObservation observation = default;
        observation = DynamicOcclusionPolicy.ApplyResult(observation, DynamicOcclusionResult.Occluded, 10, 2);
        Assert.False(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 10, 2, 2));
        observation = DynamicOcclusionPolicy.ApplyResult(observation, DynamicOcclusionResult.Occluded, 12, 2);
        Assert.True(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 12, 2, 2));
        observation = DynamicOcclusionPolicy.ApplyResult(observation, DynamicOcclusionResult.Visible, 13, 2);
        Assert.False(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 13, 2, 2));
    }

    [Fact]
    public void StaleGenerationAndResultAgeDoNotSuppress()
    {
        var observation = new DynamicOcclusionObservation(DynamicOcclusionResult.Occluded, 2, 10, 4);
        Assert.False(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 10, 5, 2));
        Assert.False(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 17, 4, 2));
        Assert.True(DynamicOcclusionPolicy.IsConfirmedOccluded(observation, 16, 4, 2));
    }

    [Fact]
    public void ReadbackAcceptanceRejectsOutOfOrderOrChangedState()
    {
        Assert.True(DynamicOcclusionPolicy.ShouldAcceptResult(4, 3, 2, 2, true, true));
        Assert.False(DynamicOcclusionPolicy.ShouldAcceptResult(3, 3, 2, 2, true, true));
        Assert.False(DynamicOcclusionPolicy.ShouldAcceptResult(4, 3, 1, 2, true, true));
        Assert.False(DynamicOcclusionPolicy.ShouldAcceptResult(4, 3, 2, 2, false, true));
        Assert.False(DynamicOcclusionPolicy.ShouldAcceptResult(4, 3, 2, 2, true, false));
    }

    [Fact]
    public void EveryRelevantCameraMustConfirm()
    {
        var confirmed = new DynamicOcclusionObservation(DynamicOcclusionResult.Occluded, 2, 10, 1);
        var missing = default(DynamicOcclusionObservation);
        Assert.True(DynamicOcclusionPolicy.CanSuppressAcrossCameras(
            new[] { confirmed, confirmed, missing }, new[] { true, true, false }, 10, 1, 2));
        Assert.False(DynamicOcclusionPolicy.CanSuppressAcrossCameras(
            new[] { confirmed, missing }, new[] { true, true }, 10, 1, 2));
        Assert.False(DynamicOcclusionPolicy.CanSuppressAcrossCameras(
            new[] { confirmed }, new[] { false }, 10, 1, 2));
    }

    [Fact]
    public void QueryOrderingRetainsHiddenButStarvationWins()
    {
        var priorities = new List<DynamicOcclusionQueryPriority>
        {
            new DynamicOcclusionQueryPriority(3, false, 5),
            new DynamicOcclusionQueryPriority(2, true, 10),
            new DynamicOcclusionQueryPriority(1, false, 0, starved: true),
        };
        priorities.Sort();
        Assert.Equal(1, priorities[0].Id);
        Assert.Equal(2, priorities[1].Id);
        Assert.Equal(3, priorities[2].Id);
    }

    [Theory]
    [InlineData(0, DynamicOcclusionSuppressionKind.ForceRenderingOff)]
    [InlineData(1, DynamicOcclusionSuppressionKind.ShadowsOnly)]
    [InlineData(2, DynamicOcclusionSuppressionKind.None)]
    [InlineData(3, DynamicOcclusionSuppressionKind.None)]
    public void SuppressionModePreservesOrdinaryShadows(
        int shadowMode,
        DynamicOcclusionSuppressionKind expected)
        => Assert.Equal(expected, DynamicOcclusionSuppressionPolicy.Select(shadowMode));

    [Fact]
    public void RestorationOnlyReclaimsModAppliedValues()
    {
        Assert.True(DynamicOcclusionSuppressionPolicy.ShouldRestoreShadowMode(1, 3));
        Assert.False(DynamicOcclusionSuppressionPolicy.ShouldRestoreShadowMode(1, 0));
        Assert.True(DynamicOcclusionSuppressionPolicy.ShouldRestoreForceRenderingOff(false, true));
        Assert.False(DynamicOcclusionSuppressionPolicy.ShouldRestoreForceRenderingOff(false, false));
        Assert.False(DynamicOcclusionSuppressionPolicy.ShouldRestoreForceRenderingOff(true, true));
    }

    private static DynamicOcclusionRendererEligibilityInput Input(
        bool meshRenderer = true,
        bool active = true,
        bool enabled = true,
        bool hasMesh = true,
        bool hasMaterials = true,
        bool opaque = true,
        bool propertyBlock = false,
        bool forceOff = false,
        int shadowMode = 1)
        => new DynamicOcclusionRendererEligibilityInput(
            meshRenderer, active, enabled, hasMesh, hasMaterials, opaque,
            propertyBlock, forceOff, shadowMode);

    private static DynamicOcclusionMaterialEligibilityInput MaterialInput(
        bool tagEligible = true,
        int renderQueue = 2450,
        bool transparentSurface = false,
        float standardBlendMode = 1f,
        bool alphaBlend = false,
        bool alphaPremultiply = false,
        bool sourceBlendOpaque = true,
        bool destinationBlendOpaque = true)
        => new DynamicOcclusionMaterialEligibilityInput(
            tagEligible, renderQueue, transparentSurface, standardBlendMode,
            alphaBlend, alphaPremultiply, sourceBlendOpaque, destinationBlendOpaque);

    private static byte[] BuildBundleHeader(string unityVersion)
    {
        using var stream = new MemoryStream();
        WriteAsciiString(stream, "UnityFS");
        stream.Write(new byte[] { 0, 0, 0, 8 });
        WriteAsciiString(stream, "5.x.x");
        WriteAsciiString(stream, unityVersion);
        return stream.ToArray();
    }

    private static void WriteAsciiString(Stream stream, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
        stream.WriteByte(0);
    }
}
