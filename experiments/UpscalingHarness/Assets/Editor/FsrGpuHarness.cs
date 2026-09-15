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
            ValidateVanillaBaseline();
            ValidateDiagnosticReadback();
            HxOpaqueLeaseChecks.Run();
            OutlineAttachmentChecks.Run();
            HxAttachmentChecks.Run();
            FsrReconstructionChecks.Run(assets.shaders, 1.5f, hdrScale: 128);
            FsrReconstructionChecks.Run(assets.shaders, 1.5f, hdrScale: .01f);
            HxCompositeChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            UpscalingRegistryChecks.Run();
            FsrPreparationChecks.Run(AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrRenderSessionChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrSessionOwnerChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrCameraPipelineChecks.Run(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
            FsrCameraPipelineChecks.RunSkyStack(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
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
    private static void ValidateVanillaBaseline()
    {
        var camera = new GameObject("Unowned baseline camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.2f, .3f, .4f, 1);
        camera.cullingMask = 0; camera.allowMSAA = false;
        var projection = camera.projectionMatrix;
        var depth = camera.depthTextureMode;
        UpscalingOpaqueBaseline baseline = null;
        int callbacks = 0; bool error = false;
        try
        {
            baseline = new UpscalingOpaqueBaseline(camera, (commands, copy) =>
            {
                commands.RequestAsyncReadback(copy, 0, 0, 1, 0, 1, 0, 1, TextureFormat.RGBAFloat, r =>
                {
                    callbacks++; error = r.hasError;
                    if (!error) error = Mathf.Abs(r.GetData<Color>()[0].r - .2f) > .025f;
                });
            });
            if (camera.targetTexture != null || camera.projectionMatrix != projection || camera.depthTextureMode != depth)
                throw new Exception("Baseline changed unowned camera state.");
            camera.Render(); AsyncGPUReadback.WaitAllRequests();
            if (!baseline.Poll() || callbacks != 1 || error) throw new Exception("One-shot vanilla baseline did not complete or preserve source colour.");
            if (camera.GetCommandBuffers(CameraEvent.BeforeForwardAlpha).Length != 0)
                throw new Exception("Baseline retained camera buffer.");
            camera.Render(); AsyncGPUReadback.WaitAllRequests();
            if (callbacks != 1 || camera.targetTexture != null || camera.projectionMatrix != projection)
                throw new Exception("Baseline replayed or changed camera.");
            Debug.Log("Vanilla baseline PASSED: one submission, exact camera state, detached callback and completed GPU retirement.");
        }
        finally { baseline?.Abandon(); UnityEngine.Object.DestroyImmediate(camera.gameObject); }
    }
    private static void ValidateDiagnosticReadback()
    {
        foreach (var format in new[] { RenderTextureFormat.ARGBHalf, RenderTextureFormat.RFloat, RenderTextureFormat.RGFloat })
        {
            var texture = new RenderTexture(16, 16, 0, format, RenderTextureReadWrite.Linear);
            texture.Create();
            var previous = RenderTexture.active;
            bool completed = false, failed = false;
            try
            {
                RenderTexture.active = texture;
                GL.Clear(false, true, new Color(.25f, .5f, 2, 1));
                AsyncGPUReadback.Request(texture, 0, 4, 8, 4, 8, 0, 1, TextureFormat.RGBAFloat, request =>
                {
                    completed = true; failed = request.hasError;
                    if (failed) return;
                    var pixels = request.GetData<Color>();
                    failed = pixels.Length != 64;
                    foreach (var p in pixels)
                        failed |= Mathf.Abs(p.r - .25f) > .001f ||
                            (format != RenderTextureFormat.RFloat && Mathf.Abs(p.g - .5f) > .001f) ||
                            (format == RenderTextureFormat.ARGBHalf && Mathf.Abs(p.b - 2) > .001f);
                });
                AsyncGPUReadback.WaitAllRequests(); // Isolated GPU test only.
                if (!completed || failed) throw new Exception("Bounded diagnostic readback failed: " + format);
            }
            finally { RenderTexture.active = previous; texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
        }
        Debug.Log("Bounded diagnostic regional HDR/depth/motion readback PASSED.");
    }
}
