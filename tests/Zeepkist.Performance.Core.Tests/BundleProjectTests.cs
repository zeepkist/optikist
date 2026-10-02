using System;
using System.IO;
using System.Text.Json;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class BundleProjectTests
{
    [Theory]
    [InlineData("DxrAssets")]
    [InlineData("ReflectionAssets")]
    public void BundleProjectsEnableNativeAssetBundleModule(string project)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.Mod.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        string manifestPath = Path.Combine(root!.FullName, "experiments", project, "Packages", "manifest.json");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        // Without this native module Unity writes shader data but omits the AssetBundle
        // object, then misleadingly rejects its own output as runtime-incompatible.
        Assert.Equal("1.0.0", manifest.RootElement.GetProperty("dependencies")
            .GetProperty("com.unity.modules.assetbundle").GetString());
    }
}
