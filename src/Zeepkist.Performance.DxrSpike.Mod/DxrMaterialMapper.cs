using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrMaterialMapper : IDisposable
{
    private readonly Shader _captureShader;
    private readonly Dictionary<int, Material> _materials = new Dictionary<int, Material>();

    private readonly Dictionary<int, Material> _sources = new Dictionary<int, Material>();
    private readonly Dictionary<int, int> _fingerprints = new Dictionary<int, int>();
    private static readonly string[] Textures = { "_MainTex", "_BaseMap", "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_EmissionMap", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMask" };
    private static readonly string[] Scalars = { "_Metallic", "_Smoothness", "_Glossiness", "_BumpScale", "_GlossMapScale", "_UsingMetallicGlossMap", "_SmoothnessTextureChannel", "_TriplanarSpace", "_TexPower", "_VertexColorStrength", "_DetailNormalMapScale", "_OcclusionStrength", "_Cutoff", "_UsingSpecGlossMap", "_PerVertexColor", "_UVSec" };
    private static readonly string[] Colors = { "_Color", "_BaseColor", "_EmissionColor", "_SpecColor" };

    public bool Refresh()
    {
        bool changed = false;
        foreach (Material source in _sources.Values)
        {
            if (source == null) continue;
            int id = source.GetInstanceID();
            int before = _fingerprints[id];
            GetOrCreate(source);
            changed |= before != _fingerprints[id];
        }
        return changed;
    }

    private static int Fingerprint(Material source)
    {
        unchecked
        {
            int hash = source.shader.GetInstanceID();
            hash = hash * 31 + source.IsKeywordEnabled("_METALLICGLOSSMAP").GetHashCode();
            hash = hash * 31 + source.IsKeywordEnabled("_SPECGLOSSMAP").GetHashCode();
            foreach (string name in Textures)
            {
                if (!source.HasProperty(name)) continue;
                Texture texture = source.GetTexture(name);
                hash = hash * 31 + (texture == null ? 0 : texture.GetInstanceID());
                hash = hash * 31 + source.GetTextureScale(name).GetHashCode();
                hash = hash * 31 + source.GetTextureOffset(name).GetHashCode();
            }
            foreach (string name in Scalars)
                if (source.HasProperty(name)) hash = hash * 31 + source.GetFloat(name).GetHashCode();
            foreach (string name in Colors)
                if (source.HasProperty(name)) hash = hash * 31 + source.GetColor(name).GetHashCode();
            return hash;
        }
    }

    public DxrMaterialMapper(Shader captureShader) => _captureShader = captureShader;

    public Material GetOrCreate(Material source)
    {
        int instanceId = source.GetInstanceID();
        int fingerprint = Fingerprint(source);
        bool exists = _materials.TryGetValue(instanceId, out Material cached) && cached != null;
        if (exists && _fingerprints[instanceId] == fingerprint) return cached!;
        if (!exists) _sources[instanceId] = source;

        Color baseColor = ReadColor(source, "_BaseColor", Color.white);
        Texture mainTexture = ReadTexture(source, "_BaseMap") ?? ReadTexture(source, "_MainTex") ?? Texture2D.whiteTexture;
        Color emission = ReadColor(source, "_EmissionColor", Color.black);
        float metallic = ReadFloat(source, "_Metallic", 0f);
        float smoothness = ReadFloat(source, "_Smoothness", ReadFloat(source, "_Glossiness", 0.5f));
        float cutoff = ReadFloat(source, "_Cutoff", 0.5f);
        var values = DxrMaterialPolicy.Map(new DxrMaterialInput(mainTexture != null, metallic, smoothness, emission.maxColorComponent));

        Material material = exists ? cached! : new Material(_captureShader)
        {
            name = $"[ZeepCentraal DXR] {source.name}",
            hideFlags = HideFlags.HideAndDontSave,
        };
        material.SetVector("_BaseColor", ShaderColor(source, "_BaseColor", baseColor));
        material.SetTexture("_MainTex", mainTexture);
        material.SetVector("_EmissionColor", ShaderColor(source, "_EmissionColor", emission));
        material.SetFloat("_Metallic", values.Metallic);
        material.SetFloat("_Smoothness", values.Smoothness);
        material.SetFloat("_Glossiness", values.Smoothness);
        material.SetFloat("_UseGlossiness", source.HasProperty("_Smoothness") ? 0 : 1);
        material.SetFloat("_SpecularWorkflow", source.HasProperty("_SpecColor") ? 1 : 0);
        material.SetFloat("_UVSec", ReadFloat(source, "_UVSec", 0));
        material.SetFloat("_VertexColorStrength", ReadFloat(source, "_VertexColorStrength", ReadFloat(source, "_PerVertexColor", 0)));
        material.SetFloat("_Cutoff", cutoff);
        material.SetVector("_Color", ShaderColor(source, "_Color", ReadColor(source, "_Color", Color.white)));
        material.SetFloat("_Triplanar", source.shader.name.StartsWith("UVFree/", StringComparison.Ordinal) ? 1 : 0);
        foreach (string property in new[] { "_BumpScale", "_GlossMapScale",
            "_SmoothnessTextureChannel", "_TriplanarSpace", "_TexPower", "_VertexColorStrength",
            "_DetailNormalMapScale", "_OcclusionStrength" })
            if (source.HasProperty(property)) material.SetFloat(property, source.GetFloat(property));
        foreach (string property in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap",
            "_EmissionMap", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMask" })
        {
            Texture? texture = ReadTexture(source, property);
            if (texture == null) { material.SetTexture(property, null); continue; }
            material.SetTexture(property, texture);
            material.SetTextureScale(property, source.GetTextureScale(property));
            material.SetTextureOffset(property, source.GetTextureOffset(property));
        }
        material.SetFloat("_HasNormal", ReadTexture(source, "_BumpMap") != null ? 1 : 0);
        material.SetFloat("_HasMetallic", ReadTexture(source, "_MetallicGlossMap") != null && ReadFloat(source, "_UsingMetallicGlossMap", source.IsKeywordEnabled("_METALLICGLOSSMAP") ? 1 : 0) > .5f ? 1 : 0);
        material.SetFloat("_HasSpecular", ReadTexture(source, "_SpecGlossMap") != null && ReadFloat(source, "_UsingSpecGlossMap", source.IsKeywordEnabled("_SPECGLOSSMAP") ? 1 : 0) > .5f ? 1 : 0);
        material.SetVector("_SpecColor", ShaderColor(source, "_SpecColor", ReadColor(source, "_SpecColor", new Color(.04f, .04f, .04f))));
        material.SetFloat("_HasDetail", ReadTexture(source, "_DetailAlbedoMap") != null ? 1 : 0);
        material.SetFloat("_HasDetailNormal", ReadTexture(source, "_DetailNormalMap") != null ? 1 : 0);

        string textureProperty = source.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
        if (source.HasProperty(textureProperty))
        {
            material.SetTextureScale("_MainTex", source.GetTextureScale(textureProperty));
            material.SetTextureOffset("_MainTex", source.GetTextureOffset(textureProperty));
        }

        _materials[instanceId] = material;
        _fingerprints[instanceId] = fingerprint;
        return material;
    }

    private static Color ShaderColor(Material source, string property, Color value)
    {
        // Exported UVFree colours are Vector properties, unlike Standard Color properties.
        // Preserve that distinction; converting all of them darkens UVFree materials.
        int index = source.shader.FindPropertyIndex(property);
        return QualitySettings.activeColorSpace == ColorSpace.Linear && index >= 0 &&
            source.shader.GetPropertyType(index) == ShaderPropertyType.Color ? value.linear : value;
    }

    public void Dispose()
    {
        foreach (Material material in _materials.Values)
        {
            if (material != null)
                UnityEngine.Object.Destroy(material);
        }

        _materials.Clear();
        _sources.Clear();
        _fingerprints.Clear();
    }

    public static DxrSurfaceKind Classify(Material material)
    {
        if (material == null || material.shader == null)
            return DxrSurfacePolicy.Classify(false, false, false, false);
        bool alphaBlend = material.IsKeywordEnabled("_ALPHABLEND_ON") ||
            material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") ||
            (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.01f);

        bool cutout = material.IsKeywordEnabled("_ALPHATEST_ON") ||
            material.renderQueue == 2450 ||
            string.Equals(material.GetTag("RenderType", false, string.Empty), "TransparentCutout", StringComparison.OrdinalIgnoreCase);
        string renderType = material.GetTag("RenderType", false, "Opaque");
        bool opaque = material.renderQueue <= 2450 &&
            (!material.HasProperty("_Mode") || material.GetFloat("_Mode") <= 0.01f) &&
            (string.Equals(renderType, "Opaque", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(renderType));
        return DxrSurfacePolicy.Classify(true, alphaBlend, cutout, opaque);
    }

    public static DxrSurfaceKind ClassifySelectedRacer(Material material)
    {
        if (material == null || material.shader == null)
            return DxrSurfacePolicy.ClassifySelectedRacer(false, false);
        bool cutout = material.IsKeywordEnabled("_ALPHATEST_ON") ||
            material.renderQueue == 2450 ||
            string.Equals(
                material.GetTag("RenderType", false, string.Empty),
                "TransparentCutout",
                StringComparison.OrdinalIgnoreCase);
        return DxrSurfacePolicy.ClassifySelectedRacer(true, cutout);
    }

    public static bool IsOpaque(Material material) => Classify(material) == DxrSurfaceKind.Opaque;

    private static Color ReadColor(Material material, string property, Color fallback)
        => material.HasProperty(property) ? material.GetColor(property) : fallback;

    private static float ReadFloat(Material material, string property, float fallback)
        => material.HasProperty(property) ? material.GetFloat(property) : fallback;

    private static Texture? ReadTexture(Material material, string property)
        => material.HasProperty(property) ? material.GetTexture(property) : null;
}
