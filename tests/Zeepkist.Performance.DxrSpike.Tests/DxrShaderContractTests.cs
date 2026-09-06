using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike.Tests;

// Source contracts complement Unity shader compilation, not native image tests.
public sealed class DxrShaderContractTests
{
    [Fact]
    public void CaptureAndRayGenerationSharePayloadLayout()
    {
        string Layout(string file) => Regex.Replace(
            Regex.Match(Read(file), @"struct ReflectionPayload\s*\{([^}]+)\}").Groups[1].Value,
            @"\s+", " ").Trim();
        Assert.NotEmpty(Layout("DxrCapture.shader"));
        Assert.Equal(Layout("DxrCapture.shader"), Layout("DxrReflections.raytrace"));
    }

    [Theory]
    [InlineData("_BumpMap")]
    [InlineData("_MetallicGlossMap")]
    [InlineData("_SpecGlossMap")]
    [InlineData("_DetailNormalMap")]
    [InlineData("_OcclusionMap")]
    [InlineData("_EmissionMap")]
    public void CaptureSamplesMaterialMaps(string map)
    {
        string source = Read("DxrCapture.shader");
        Assert.True(source.Contains("ReadMap(" + map, StringComparison.Ordinal) ||
            source.Contains(map + ".SampleLevel", StringComparison.Ordinal));
    }

    [Fact]
    public void ReflectionCompositionPreservesSurfaceLighting()
    {
        string source = Read("DxrComposite.shader");
        Assert.Contains("result += reflection * weight", source);
        Assert.DoesNotContain("lerp(result, reflection", source);
        Assert.DoesNotContain("result / (1", source);
        Assert.Contains("gbuffer1.rgb", source);
    }

    [Fact]
    public void HistoryRejectsGeometryNormalAndRoughnessChanges()
    {
        string source = Read("DxrVolumetricResolve.compute");
        Assert.Contains("#pragma kernel ResolveReflections", source);
        Assert.Contains("_DxrReflectionHistoryValid", source);
        Assert.Contains("_DxrReflectionPreviousNormal", source);
        Assert.Contains("_DxrReflectionPreviousMeta", source);
    }

    [Fact]
    public void FogIntegratesExtinctionAndDoesNotDoubleTintOutput()
    {
        string source = Read("DxrReflections.raytrace");
        Assert.Contains("integratedStep", source);
        Assert.Contains("_DxrCameraNear", source);
        Assert.DoesNotContain("directionalDensity * stepLength", source);
        Assert.DoesNotContain("scattering = ApplyTint", source);
    }

    [Fact]
    public void VolumetricHistoryUsesWorldSurfaceAndNormalsNotRawDepthDifference()
    {
        string source = Read("DxrVolumetricResolve.compute");
        Assert.Contains("length(previousSurface.xyz-centerWorld)", source);
        Assert.Contains("dot(previousNormal,centerNormal)", source);
        Assert.DoesNotContain("abs(previousDepth - centerDepth)", source);
    }

    private static string Read(string file)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.DxrSpike.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!.FullName, "experiments", "DxrAssets", "Assets", file));
    }
}
