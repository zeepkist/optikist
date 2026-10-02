using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist;

// One cache per renderer. No sharedMaterial/material access: never instantiate source materials.
internal sealed class ReflectionRendererSync
{
    private readonly List<Material> _materials = new List<Material>(4);
    private Material[] _published = Array.Empty<Material>();
    private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
    private bool _layoutDirty = true;
    private bool _materialsCaptured;

    public void InvalidateLayout() => _layoutDirty = true;

    public void Synchronize(Renderer source, Renderer proxy)
    {
        source.GetSharedMaterials(_materials);
        bool changed = !_materialsCaptured || _materials.Count != _published.Length;
        if (!changed)
            for (int index = 0; index < _published.Length; index++)
                if (_materials[index] != _published[index]) { changed = true; break; }
        if (changed)
        {
            if (_published.Length != _materials.Count) _published = new Material[_materials.Count];
            _materials.CopyTo(_published);
            proxy.sharedMaterials = _published;
            _materialsCaptured = true;
        }

        source.GetPropertyBlock(_block);
        proxy.SetPropertyBlock(_block.isEmpty ? null : _block);
        for (int index = 0; index < _materials.Count; index++)
        {
            // Empty indexed blocks must clear old overrides, preserving renderer-wide fallback.
            source.GetPropertyBlock(_block, index);
            proxy.SetPropertyBlock(_block.isEmpty ? null : _block, index);
        }

        if (source is SkinnedMeshRenderer sourceSkinned && proxy is SkinnedMeshRenderer proxySkinned)
        {
            if (_layoutDirty || proxySkinned.sharedMesh != sourceSkinned.sharedMesh ||
                proxySkinned.rootBone != sourceSkinned.rootBone)
            {
                proxySkinned.sharedMesh = sourceSkinned.sharedMesh;
                proxySkinned.bones = sourceSkinned.bones;
                proxySkinned.rootBone = sourceSkinned.rootBone;
                _layoutDirty = false;
            }
            if (proxySkinned.quality != sourceSkinned.quality) proxySkinned.quality = sourceSkinned.quality;
            if (proxySkinned.localBounds != sourceSkinned.localBounds) proxySkinned.localBounds = sourceSkinned.localBounds;
            Mesh mesh = sourceSkinned.sharedMesh;
            if (mesh == null) return;
            for (int index = 0; index < mesh.blendShapeCount; index++)
            {
                float weight = sourceSkinned.GetBlendShapeWeight(index);
                if (proxySkinned.GetBlendShapeWeight(index) != weight) proxySkinned.SetBlendShapeWeight(index, weight);
            }
        }
    }
}
