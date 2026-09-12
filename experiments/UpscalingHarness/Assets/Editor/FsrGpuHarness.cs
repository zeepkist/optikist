using System;
using System.Linq;
using System.Reflection;
using FidelityFX;
using FidelityFX.FSR3;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class FsrGpuHarness
{
    public static void Validate()
    {
        if (Application.unityVersion != "2021.3.10f1" || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            throw new NotSupportedException("FSR gate requires Unity 2021.3.10f1 DX11.");
        var assets = ScriptableObject.CreateInstance<Fsr3UpscalerAssets>();
        // Reset resolves only the embedded package shaders in this isolated project.
        typeof(Fsr3UpscalerAssets).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(assets, null);
        foreach (var field in typeof(Fsr3UpscalerShaders).GetFields())
        {
            var shader = (ComputeShader)field.GetValue(assets.shaders);
            if (shader == null || !shader.HasKernel("CS")) throw new InvalidOperationException("Missing FSR kernel: " + field.Name);
        }
        try
        {
            HxOpaqueLeaseChecks.Run();
            HxCompositeChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            UpscalingRegistryChecks.Run();
            FsrPreparationChecks.Run(AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrRenderSessionChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrSessionOwnerChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrCameraPipelineChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            foreach (float ratio in new[] { 1.5f, 1.7f, 2f })
            {
                FsrReconstructionChecks.Run(assets.shaders, ratio);
                FsrReconstructionChecks.Run(assets.shaders, ratio, 256, 160);
            }
            string[] names = typeof(Fsr3UpscalerShaders).GetFields().Select(f => AssetDatabase.GetAssetPath((ComputeShader)f.GetValue(assets.shaders)))
                .Concat(new[] { "Assets/FsrPrepare.compute" }).Distinct().ToArray();
            string output = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../../artifacts/fsr-assets"));
            System.IO.Directory.CreateDirectory(output);
            var manifest = BuildPipeline.BuildAssetBundles(output, new[] { new AssetBundleBuild
            { assetBundleName = "ZeepCentraal.Optikist.upscaling", assetNames = names } },
                BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
            if (manifest == null) throw new InvalidOperationException("FSR shader bundle build failed.");
            string bundlePath = System.IO.Path.Combine(output, "ZeepCentraal.Optikist.upscaling");
            string hash;
            using (var stream = System.IO.File.OpenRead(bundlePath))
            using (var sha = System.Security.Cryptography.SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            using (var bundled = new Fsr31ShaderBundle(bundlePath, hash))
            {
                FsrReconstructionChecks.Run(bundled.Shaders, 1.5f);
                FsrPreparationChecks.Run(bundled.Preparation);
            }
            Debug.Log("FSR shader bundle built: " + output);
            Debug.Log("Upscaling harness fsr gate PASSED: Direct3D11.");
        }
        finally { UnityEngine.Object.DestroyImmediate(assets); }
    }
}
