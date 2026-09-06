using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class OcclusionAssetBundleBuilder
{
    private const string BundleName = "ZeepCentraal.Optikist.occlusion";
    private const string RequiredUnityVersion = "2021.3.10f1";

    public static void BuildFromCommandLine()
    {
        if (!string.Equals(Application.unityVersion, RequiredUnityVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Occlusion AssetBundle requires Unity {RequiredUnityVersion}; current editor is " +
                $"{Application.unityVersion}.");
        }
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
        ValidateBundle(bundlePath);
        Debug.Log($"Occlusion AssetBundle built: {bundlePath}");
    }

    public static void ValidateFromCommandLine()
    {
        ValidateBundle(Path.Combine(GetArgument("-occlusionOutput"), BundleName));
    }

    private static void ValidateBundle(string path)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null)
            throw new InvalidOperationException($"Occlusion bundle failed load validation: {path}");
        try
        {
            ComputeShader shader = bundle.LoadAsset<ComputeShader>("Assets/DynamicOcclusion.compute");
            if (shader == null)
                throw new InvalidOperationException("Occlusion compute shader failed typed load validation.");
            foreach (string name in new[] { "CopyDepth", "ReduceMaxDepth", "TestBounds" })
            {
                // Null graphics devices cannot resolve GPU platform kernels.
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                    continue;
                if (!shader.HasKernel(name))
                    throw new InvalidOperationException($"Missing occlusion kernel: {name}");
                if (!shader.IsSupported(shader.FindKernel(name)))
                    throw new InvalidOperationException($"Unsupported occlusion kernel: {name}");
            }
            Debug.Log($"Occlusion AssetBundle validated: {path}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");
        }
        finally { bundle.Unload(true); }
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
