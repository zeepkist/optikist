using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using ZeepCentraal.Optikist;

namespace ZeepCentraal.Raykist;

internal sealed class DxrAssets : IDisposable
{
    public const string BundleFileName = "ZeepCentraal.Raykist.dxr";
    private AssetBundle? _bundle;

    public RayTracingShader RayTracingShader { get; private set; } = null!;
    public Shader CaptureShader { get; private set; } = null!;
    public Shader CompositeShader { get; private set; } = null!;
    public ComputeShader VolumetricResolveShader { get; private set; } = null!;
    public ComputeShader DdgiUpdateShader { get; private set; } = null!;

    public static DxrAssets Load()
    {
        string? directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (string.IsNullOrEmpty(directory))
            throw new InvalidOperationException("Could not resolve DXR plugin directory.");

        string path = Path.Combine(directory, BundleFileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"DXR AssetBundle is missing: {path}", path);

        string identity = BundleFileIdentity.Describe(path);
        Debug.Log($"Raykist loading AssetBundle: {identity}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");
        AssetBundle bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null)
            throw new InvalidOperationException($"Unity could not load DXR AssetBundle: {identity}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");

        try
        {
            var assets = new DxrAssets
            {
                _bundle = bundle,
                RayTracingShader = LoadSingle<RayTracingShader>(bundle, "DXR ray-tracing shader"),
                CaptureShader = LoadSingle<Shader>(bundle, "DXR capture/composite shaders", "ZeepCentraal/DXR/Capture"),
                CompositeShader = LoadSingle<Shader>(bundle, "DXR capture/composite shaders", "Hidden/ZeepCentraal/DXR/Composite"),
                VolumetricResolveShader = LoadSingle<ComputeShader>(
                    bundle, "DXR volumetric resolve compute shader", objectName: "DxrVolumetricResolve"),
                DdgiUpdateShader = LoadSingle<ComputeShader>(
                    bundle, "DXR DDGI update compute shader", objectName: "DxrDdgiUpdate"),
            };
            if (!assets.VolumetricResolveShader.HasKernel("ResolveReflections"))
                throw new InvalidOperationException("DXR bundle lacks material-fidelity reflection resolve; rebuild the matching AssetBundle.");
            return assets;
        }
        catch
        {
            bundle.Unload(true);
            throw;
        }
    }

    public void Dispose()
    {
        // Unity may destroy the native object before plugin OnDestroy runs.
        if (_bundle != null)
            _bundle.Unload(true);
        _bundle = null;
        RayTracingShader = null!;
        CaptureShader = null!;
        CompositeShader = null!;
        VolumetricResolveShader = null!;
        DdgiUpdateShader = null!;
    }

    private static T LoadSingle<T>(
        AssetBundle bundle,
        string description,
        string? shaderName = null,
        string? objectName = null)
        where T : UnityEngine.Object
    {
        T[] candidates = bundle.LoadAllAssets<T>();
        for (int index = 0; index < candidates.Length; index++)
        {
            if (shaderName != null && (!(candidates[index] is Shader shader) || shader.name != shaderName))
                continue;
            if (objectName != null && candidates[index].name != objectName)
                continue;
            if (shaderName != null || objectName != null || candidates.Length == 1)
                return candidates[index];
        }

        throw new InvalidOperationException($"AssetBundle contains no compatible {description}.");
    }
}
