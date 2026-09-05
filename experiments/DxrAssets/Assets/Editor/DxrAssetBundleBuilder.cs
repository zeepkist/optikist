using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class DxrAssetBundleBuilder
{
    private const string BundleName = "zeepkist.performance.dxr";

    public static void BuildFromCommandLine()
    {
        string output = GetArgument("-dxrOutput");
        if (string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("-dxrOutput argument is required.");

        Directory.CreateDirectory(output);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(
            BuildTarget.StandaloneWindows64,
            new[] { GraphicsDeviceType.Direct3D12 });

        var bundle = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = new[]
            {
                "Assets/DxrReflections.raytrace",
                "Assets/DxrCapture.shader",
                "Assets/DxrComposite.shader",
                "Assets/DxrVolumetricResolve.compute",
                "Assets/DxrDdgiUpdate.compute",
            },
        };

        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
            output,
            new[] { bundle },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.StrictMode,
            BuildTarget.StandaloneWindows64);
        string bundlePath = Path.Combine(output, BundleName);
        if (manifest == null || !File.Exists(bundlePath))
            throw new InvalidOperationException("Unity did not produce DXR AssetBundle.");

        ValidateManifest(bundlePath + ".manifest");
        Debug.Log($"DXR AssetBundle built: {bundlePath}");
    }

    private static void ValidateManifest(string manifestPath)
    {
        if (!File.Exists(manifestPath))
            throw new InvalidOperationException("Unity did not produce DXR bundle manifest.");

        string manifest = File.ReadAllText(manifestPath);
        if (!manifest.Contains("Assets/DxrReflections.raytrace") ||
            !manifest.Contains("Assets/DxrCapture.shader") ||
            !manifest.Contains("Assets/DxrComposite.shader") ||
            !manifest.Contains("Assets/DxrVolumetricResolve.compute") ||
            !manifest.Contains("Assets/DxrDdgiUpdate.compute"))
        {
            throw new InvalidOperationException("Generated bundle manifest is missing one or more DXR assets.");
        }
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
