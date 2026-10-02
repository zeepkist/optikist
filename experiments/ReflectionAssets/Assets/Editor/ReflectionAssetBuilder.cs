using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

public static class ReflectionAssetBuilder
{
    public static void Build()
    {
        if (Application.unityVersion != "2021.3.10f1") throw new InvalidOperationException("Reflection bundle requires Unity 2021.3.10f1.");
        ValidateCoordinates();
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Build"));
        Directory.CreateDirectory(output);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        string[] shaders = { "Assets/PlanarComposite.shader", "Assets/Vendor/ScreenSpaceReflections.shader" };
        foreach (string path in shaders)
        {
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (source == null || ShaderUtil.GetShaderMessages(source).Any(message => message.severity == ShaderCompilerMessageSeverity.Error))
                throw new InvalidOperationException("Reflection shader compiler error: " + path);
        }
        var build = new AssetBundleBuild { assetBundleName = "ZeepCentraal.Optikist.reflections", assetNames = shaders };
        var manifest = BuildPipeline.BuildAssetBundles(output, new[] { build }, BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new InvalidOperationException("Reflection bundle build failed.");
        var bundle = AssetBundle.LoadFromFile(Path.Combine(output, build.assetBundleName));
        if (bundle == null) throw new InvalidOperationException("Reflection bundle load failed.");
        try
        {
            foreach (string path in shaders)
            {
                var shader = bundle.LoadAsset<Shader>(path);
                if (shader == null || !shader.isSupported) throw new InvalidOperationException("Reflection shader unsupported: " + path);
            }
        }
        finally { bundle.Unload(true); }
        Debug.Log("Reflection AssetBundle validated: Unity=" + Application.unityVersion);
        ReflectionRenderRegression.Begin(Path.Combine(output, build.assetBundleName));
    }

    private static void ValidateCoordinates()
    {
        foreach (var normal in new[] { Vector3.up, Vector3.right, new Vector3(1, 2, 3).normalized })
        {
            var point = new Vector3(3, 7, -5);
            var plane = new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, point));
            var matrix = ZeepCentraal.Optikist.PlanarReflectionMath.ReflectionMatrix(plane);
            var input = point + normal * 4;
            if ((matrix.MultiplyPoint(input) - (point - normal * 4)).sqrMagnitude > 0.000001f ||
                (matrix.MultiplyPoint(matrix.MultiplyPoint(input)) - input).sqrMagnitude > 0.000001f ||
                (matrix.MultiplyPoint(point) - point).sqrMagnitude > 0.000001f)
                throw new InvalidOperationException("Planar world-coordinate validation failed.");
        }
    }
}
