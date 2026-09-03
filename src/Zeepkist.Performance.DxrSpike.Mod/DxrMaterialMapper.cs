using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrMaterialMapper : IDisposable
{
    private readonly Shader _captureShader;
    private readonly Dictionary<int, Material> _materials = new Dictionary<int, Material>();

    public DxrMaterialMapper(Shader captureShader) => _captureShader = captureShader;

    public Material GetOrCreate(Material source)
    {
        int instanceId = source.GetInstanceID();
        if (_materials.TryGetValue(instanceId, out Material cached) && cached != null)
            return cached;

        Color baseColor = ReadColor(source, "_BaseColor", ReadColor(source, "_Color", Color.white));
        Texture mainTexture = ReadTexture(source, "_BaseMap") ?? ReadTexture(source, "_MainTex") ?? Texture2D.whiteTexture;
        Color emission = ReadColor(source, "_EmissionColor", Color.black);
        float metallic = ReadFloat(source, "_Metallic", 0f);
        float smoothness = ReadFloat(source, "_Smoothness", ReadFloat(source, "_Glossiness", 0.5f));
        var values = DxrMaterialPolicy.Map(new DxrMaterialInput(mainTexture != null, metallic, smoothness, emission.maxColorComponent));

        var material = new Material(_captureShader)
        {
            name = $"[ZeepCentraal DXR] {source.name}",
            hideFlags = HideFlags.HideAndDontSave,
        };
        material.SetColor("_BaseColor", baseColor);
        material.SetTexture("_MainTex", mainTexture);
        material.SetColor("_EmissionColor", emission);
        material.SetFloat("_Metallic", values.Metallic);
        material.SetFloat("_Smoothness", values.Smoothness);

        string textureProperty = source.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
        if (source.HasProperty(textureProperty))
        {
            material.SetTextureScale("_MainTex", source.GetTextureScale(textureProperty));
            material.SetTextureOffset("_MainTex", source.GetTextureOffset(textureProperty));
        }

        _materials[instanceId] = material;
        return material;
    }

    public void Dispose()
    {
        foreach (Material material in _materials.Values)
        {
            if (material != null)
                UnityEngine.Object.Destroy(material);
        }

        _materials.Clear();
    }

    public static bool IsOpaque(Material material)
    {
        if (material == null || material.shader == null)
            return false;
        if (material.renderQueue >= 2450)
            return false;
        if (material.HasProperty("_Mode") && material.GetFloat("_Mode") > 0.01f)
            return false;
        if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.01f)
            return false;
        if (material.IsKeywordEnabled("_ALPHATEST_ON") || material.IsKeywordEnabled("_ALPHABLEND_ON") || material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
            return false;

        string renderType = material.GetTag("RenderType", false, "Opaque");
        return string.Equals(renderType, "Opaque", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(renderType);
    }

    private static Color ReadColor(Material material, string property, Color fallback)
        => material.HasProperty(property) ? material.GetColor(property) : fallback;

    private static float ReadFloat(Material material, string property, float fallback)
        => material.HasProperty(property) ? material.GetFloat(property) : fallback;

    private static Texture? ReadTexture(Material material, string property)
        => material.HasProperty(property) ? material.GetTexture(property) : null;
}
