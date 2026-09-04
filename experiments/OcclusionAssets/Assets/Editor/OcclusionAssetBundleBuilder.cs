using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class OcclusionAssetBundleBuilder
{
    private const string BundleName = "zeepkist.performance.occlusion";

    public static void BuildFromCommandLine()
    {
        string output = GetArgument("-occlusionOutput");
        if (string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("-occlusionOutput argument is required.");

        Directory.CreateDirectory(output);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(
            BuildTarget.StandaloneWindows64,
            new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12 });
        var bundle = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = new[] { "Assets/DynamicOcclusion.compute" },
        };
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
            output,
            new[] { bundle },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.StrictMode,
            BuildTarget.StandaloneWindows64);
        string bundlePath = Path.Combine(output, BundleName);
        if (manifest == null || !File.Exists(bundlePath))
            throw new InvalidOperationException("Unity did not produce occlusion AssetBundle.");
        string manifestPath = bundlePath + ".manifest";
        if (!File.Exists(manifestPath) || !File.ReadAllText(manifestPath).Contains("Assets/DynamicOcclusion.compute"))
            throw new InvalidOperationException("Generated occlusion bundle manifest is missing compute shader.");
        Debug.Log($"Occlusion AssetBundle built: {bundlePath}");
    }

    private static string GetArgument(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
                return arguments[index + 1];
        }
        return string.Empty;
    }
}
