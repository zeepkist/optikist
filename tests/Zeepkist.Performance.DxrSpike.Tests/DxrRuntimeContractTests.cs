using System;
using System.IO;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike.Tests;

public sealed class DxrRuntimeContractTests
{
    [Fact]
    public void RenderedCameraUsesInverseViewInsteadOfTransformTrs()
    {
        string source = ReadRuntimeSource("DxrRuntimeV2.cs");
        Assert.Contains("camera.cameraToWorldMatrix", source);
        Assert.Contains("cameraToWorld.MultiplyPoint(Vector3.zero)", source);
        Assert.DoesNotContain("Matrix4x4.TRS(", source);
    }

    [Fact]
    public void GeometryDiagnosticsDoNotCallUnsafeNativeSizeQuery()
    {
        // The live crash's managed stack ended at this optional native query.
        Assert.DoesNotContain(".GetSize(", ReadRuntimeSource("DxrSceneGeometry.cs"));
    }

    [Fact]
    public void DisablingShadowsDoesNotResetReflectionHistory()
    {
        string source = ReadRuntimeSource("DxrSharedFrameRenderer.cs");
        int start = source.IndexOf("private void EnsureTargets", StringComparison.Ordinal);
        int shadows = source.IndexOf("if (options.EnableDxrSunShadows", start, StringComparison.Ordinal);
        int volumes = source.IndexOf("if (options.EnableDxrVolumetricLighting)", shadows, StringComparison.Ordinal);
        Assert.DoesNotContain("_reflectionHistoryValid", source.Substring(shadows, volumes-shadows));
    }

    private static string ReadRuntimeSource(string file)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.DxrSpike.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!.FullName, "src",
            "Zeepkist.Performance.DxrSpike.Mod", file));
    }
}
