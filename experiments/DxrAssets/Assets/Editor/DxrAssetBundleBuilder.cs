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
        if (Application.unityVersion != "2021.3.10f1")
            throw new InvalidOperationException($"DXR AssetBundle requires Unity 2021.3.10f1; current editor is {Application.unityVersion}.");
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
        ValidateBundle(bundlePath);
        Debug.Log($"DXR AssetBundle built: {bundlePath}");
    }

    public static void ValidateFromCommandLine()
    {
        ValidateBundle(Path.Combine(GetArgument("-dxrOutput"), BundleName));
    }

    private static void ValidateBundle(string path)
    {
        ValidateCameraCoordinates();
        AssetBundle bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null)
            throw new InvalidOperationException($"DXR bundle failed load validation: {path}");
        try
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && !SystemInfo.supportsRayTracing)
                throw new InvalidOperationException("GPU validation requires a DXR-capable Direct3D12 device.");
            if (bundle.LoadAsset<UnityEngine.Experimental.Rendering.RayTracingShader>("Assets/DxrReflections.raytrace") == null)
                throw new InvalidOperationException("DXR ray-tracing shader failed typed load validation.");
            foreach (string name in new[] { "DxrCapture", "DxrComposite" })
            {
                Shader shader = bundle.LoadAsset<Shader>($"Assets/{name}.shader");
                if (shader == null || (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && !shader.isSupported))
                    throw new InvalidOperationException($"DXR shader failed validation: {name}");
            }
            ValidateCompute(bundle, "DxrVolumetricResolve", new[] { "ResolveVolumetrics", "CopyNoiseVolume", "ResolveReflections" });
            ValidateCompute(bundle, "DxrDdgiUpdate", new[] { "UpdateIrradiance", "UpdateDistance", "ClearScrolledProbes" });
            Debug.Log($"DXR AssetBundle validated: {path}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");
        }
        finally { bundle.Unload(true); }
    }

    private static void ValidateCompute(AssetBundle bundle, string name, string[] kernels)
    {
        ComputeShader shader = bundle.LoadAsset<ComputeShader>($"Assets/{name}.compute");
        if (shader == null)
            throw new InvalidOperationException($"DXR compute shader failed typed load validation: {name}");
        foreach (string kernel in kernels)
        {
            // Null graphics devices cannot resolve GPU platform kernels.
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                continue;
            if (!shader.HasKernel(kernel))
                throw new InvalidOperationException($"Missing DXR kernel: {name}/{kernel}");
            if (!shader.IsSupported(shader.FindKernel(kernel)))
                throw new InvalidOperationException($"Unsupported DXR kernel: {name}/{kernel}");
        }
    }

    private static void ValidateCameraCoordinates()
    {
        var owner = new GameObject("DXR camera-coordinate validation");
        try
        {
            Camera camera = owner.AddComponent<Camera>();
            camera.enabled = false;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1000f;
            foreach (Vector3 rotation in new[] { Vector3.zero, new Vector3(35f, 75f, 10f) })
            {
                owner.transform.SetPositionAndRotation(new Vector3(10f, 25f, -30f), Quaternion.Euler(rotation));
                Matrix4x4 projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false);
                foreach (Vector3 local in new[] { new Vector3(0, 0, 10), new Vector3(2, 3, 15), new Vector3(-4, -2, 20) })
                {
                    Vector3 world = owner.transform.TransformPoint(local);
                    Vector3 viewport = camera.WorldToViewportPoint(world);
                    Vector4 clip = projection * camera.worldToCameraMatrix * new Vector4(world.x, world.y, world.z, 1);
                    Vector4 view = projection.inverse * new Vector4(viewport.x * 2 - 1, viewport.y * 2 - 1, clip.z / clip.w, 1);
                    view /= view.w;
                    Vector3 reconstructed = camera.cameraToWorldMatrix.MultiplyPoint(new Vector3(view.x, view.y, view.z));
                    if (Vector3.Distance(world, reconstructed) > 0.01f)
                        throw new InvalidOperationException("DXR viewport/depth reconstruction round-trip failed.");
                }
            }
            Debug.Log("DXR camera-coordinate round-trip validated (translated, rotated, off-centre points).");
        }
        finally { UnityEngine.Object.DestroyImmediate(owner); }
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
