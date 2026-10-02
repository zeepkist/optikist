using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

internal static class ReflectionRacerProxyRuntime
{
    private sealed class ProxyEntry
    {
        public Renderer Source = null!;
        public Renderer Proxy = null!;
        public MeshFilter? SourceMeshFilter;
        public MeshFilter? ProxyMeshFilter;
        public SkinnedMeshRenderer? SourceSkinned;
        public SkinnedMeshRenderer? ProxySkinned;
        public readonly MaterialPropertyBlock PropertyBlock = new MaterialPropertyBlock();
    }

    private const string ProxyName = "ZeepCentraal Reflection Racer Proxy";
    private static readonly List<ProxyEntry> Proxies = new List<ProxyEntry>(64);
    private static readonly bool[] OccupiedLayers = new bool[32];

    private static UnityEngine.Object? _subjectIdentity;
    private static Transform? _primaryRoot;
    private static Transform? _secondaryRoot;
    private static SkyboxManager? _maskManager;
    private static ReflectionProbe? _maskProbe;
    private static int _proxyLayer = -1;
    private static bool _maskAdded;
    private static bool _subjectDirty = true;
    private static bool _warnedNoLayer;

    public static void Prepare(
        SkyboxManager manager,
        ReflectionProbe realtimeProbe,
        Camera activeCamera,
        UnityEngine.Object subjectIdentity,
        Transform primaryRoot,
        Transform? secondaryRoot)
    {
        bool subjectChanged = !ReferenceEquals(_subjectIdentity, subjectIdentity) ||
            !ReferenceEquals(_primaryRoot, primaryRoot) ||
            !ReferenceEquals(_secondaryRoot, secondaryRoot);
        if (subjectChanged)
            Clear();

        if (!EnsureCaptureLayer(manager, realtimeProbe, activeCamera))
        {
            DestroyProxies();
            return;
        }

        if (subjectChanged || _subjectDirty)
        {
            RebuildProxies(subjectIdentity, primaryRoot, secondaryRoot);
        }

        SynchronizeProxies();
    }

    public static void ReapplyMask(SkyboxManager manager, ReflectionProbe realtimeProbe)
    {
        if (_maskAdded &&
            ReferenceEquals(_maskManager, manager) &&
            ReferenceEquals(_maskProbe, realtimeProbe) &&
            ReflectionCapturePolicy.IsProxyLayer(_proxyLayer))
        {
            int current = realtimeProbe.cullingMask;
            int desired = ReflectionCapturePolicy.AddLayerToMask(current, _proxyLayer);
            if (current != desired) realtimeProbe.cullingMask = desired;
        }
    }

    public static void ValidateExistingCaptureLayer(SkyboxManager manager, ReflectionProbe realtimeProbe, Camera camera)
    {
        // Proxies remain alive between captures. Keep them hidden if a camera mask changes while idle.
        if (_maskAdded) EnsureCaptureLayer(manager, realtimeProbe, camera);
    }

    public static void InvalidateLocalPlayer(SetupCar setup)
    {
        if (ReferenceEquals(_subjectIdentity, setup))
            _subjectDirty = true;
    }

    public static void InvalidateRendererRoot(SetupModelCar setup)
    {
        if (ReferenceEquals(_primaryRoot, setup.transform) ||
            ReferenceEquals(_secondaryRoot, setup.transform))
        {
            _subjectDirty = true;
        }
    }

    public static void Clear()
    {
        DestroyProxies();
        RemoveCaptureMask();
    }

    public static void ResetForScene()
    {
        Clear();
        _warnedNoLayer = false;
    }

    public static void ResetWarning() => _warnedNoLayer = false;

    private static bool EnsureCaptureLayer(
        SkyboxManager manager,
        ReflectionProbe realtimeProbe,
        Camera activeCamera)
    {
        int currentBit = ReflectionCapturePolicy.IsProxyLayer(_proxyLayer)
            ? 1 << _proxyLayer
            : 0;
        int staticMask = manager.reflectionProbe == null ? 0 : manager.reflectionProbe.cullingMask;
        bool currentLayerSafe = _maskAdded &&
            ReferenceEquals(_maskManager, manager) &&
            ReferenceEquals(_maskProbe, realtimeProbe) &&
            string.IsNullOrEmpty(LayerMask.LayerToName(_proxyLayer)) &&
            (activeCamera.cullingMask & currentBit) == 0 &&
            (staticMask & currentBit) == 0;

        if (currentLayerSafe)
        {
            ReapplyMask(manager, realtimeProbe);
            return true;
        }

        DestroyProxies();
        RemoveCaptureMask();
        Array.Clear(OccupiedLayers, 0, OccupiedLayers.Length);
        for (int layer = ReflectionCapturePolicy.FirstProxyLayer;
             layer <= ReflectionCapturePolicy.LastProxyLayer;
             layer++)
        {
            if (!string.IsNullOrEmpty(LayerMask.LayerToName(layer)))
                OccupiedLayers[layer] = true;
        }

        Renderer[] loadedRenderers = UnityEngine.Object.FindObjectsOfType<Renderer>(true);
        foreach (Renderer renderer in loadedRenderers)
        {
            if (renderer == null || IsProxyRenderer(renderer))
                continue;
            int layer = renderer.gameObject.layer;
            if (layer >= 0 && layer < OccupiedLayers.Length)
                OccupiedLayers[layer] = true;
        }

        int proxyLayer = ReflectionCapturePolicy.SelectSafeProxyLayer(
            activeCamera.cullingMask,
            staticMask,
            realtimeProbe.cullingMask,
            OccupiedLayers);
        if (proxyLayer < 0)
        {
            if (!_warnedNoLayer)
            {
                _warnedNoLayer = true;
                PerformanceRuntime.Logger.LogWarning(
                    "Racer reflection injection disabled: no unused capture-only layer is available.");
            }
            return false;
        }

        _maskManager = manager;
        _maskProbe = realtimeProbe;
        _proxyLayer = proxyLayer;
        _maskAdded = true;
        realtimeProbe.cullingMask = ReflectionCapturePolicy.AddLayerToMask(
            realtimeProbe.cullingMask,
            proxyLayer);
        return true;
    }

    private static void RebuildProxies(
        UnityEngine.Object subjectIdentity,
        Transform primaryRoot,
        Transform? secondaryRoot)
    {
        DestroyProxies();
        _subjectIdentity = subjectIdentity;
        _primaryRoot = primaryRoot;
        _secondaryRoot = secondaryRoot;
        CreateProxies(primaryRoot);
        if (secondaryRoot != null && !ReferenceEquals(primaryRoot, secondaryRoot))
            CreateProxies(secondaryRoot);
        _subjectDirty = false;
    }

    private static void CreateProxies(Transform root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer source in renderers)
        {
            if (source == null ||
                IsProxyRenderer(source) ||
                source.GetComponentInParent<DisplayPlayerName>() != null)
            {
                continue;
            }

            ProxyEntry? entry = CreateProxy(source);
            if (entry != null)
                Proxies.Add(entry);
        }
    }

    private static ProxyEntry? CreateProxy(Renderer source)
    {
        MeshFilter? sourceMeshFilter = null;
        if (source is MeshRenderer)
        {
            sourceMeshFilter = source.GetComponent<MeshFilter>();
            if (sourceMeshFilter == null || sourceMeshFilter.sharedMesh == null)
                return null;
        }
        else if (!(source is SkinnedMeshRenderer))
        {
            return null;
        }

        var proxyObject = new GameObject(ProxyName)
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = _proxyLayer,
        };
        proxyObject.transform.SetParent(source.transform, false);

        Renderer proxy;
        MeshFilter? proxyMeshFilter = null;
        SkinnedMeshRenderer? sourceSkinned = source as SkinnedMeshRenderer;
        SkinnedMeshRenderer? proxySkinned = null;
        if (sourceSkinned != null)
        {
            proxySkinned = proxyObject.AddComponent<SkinnedMeshRenderer>();
            proxySkinned.sharedMesh = sourceSkinned.sharedMesh;
            proxySkinned.bones = sourceSkinned.bones;
            proxySkinned.rootBone = sourceSkinned.rootBone;
            proxySkinned.quality = sourceSkinned.quality;
            proxySkinned.localBounds = sourceSkinned.localBounds;
            proxySkinned.updateWhenOffscreen = true;
            proxySkinned.skinnedMotionVectors = false;
            proxy = proxySkinned;
        }
        else
        {
            proxyMeshFilter = proxyObject.AddComponent<MeshFilter>();
            proxyMeshFilter.sharedMesh = sourceMeshFilter!.sharedMesh;
            proxy = proxyObject.AddComponent<MeshRenderer>();
        }

        proxy.sharedMaterials = source.sharedMaterials;
        proxy.shadowCastingMode = source.shadowCastingMode;
        proxy.receiveShadows = source.receiveShadows;
        proxy.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        proxy.allowOcclusionWhenDynamic = source.allowOcclusionWhenDynamic;
        proxy.sortingLayerID = source.sortingLayerID;
        proxy.sortingOrder = source.sortingOrder;
        proxy.lightProbeUsage = LightProbeUsage.Off;
        proxy.reflectionProbeUsage = ReflectionProbeUsage.Off;
        proxy.enabled = false;

        return new ProxyEntry
        {
            Source = source,
            Proxy = proxy,
            SourceMeshFilter = sourceMeshFilter,
            ProxyMeshFilter = proxyMeshFilter,
            SourceSkinned = sourceSkinned,
            ProxySkinned = proxySkinned,
        };
    }

    private static void SynchronizeProxies()
    {
        foreach (ProxyEntry entry in Proxies)
        {
            Renderer source = entry.Source;
            Renderer proxy = entry.Proxy;
            if (source == null || proxy == null)
            {
                _subjectDirty = true;
                continue;
            }

            bool enabled = source.enabled && !source.forceRenderingOff;
            if (proxy.enabled != enabled)
                proxy.enabled = enabled;
            if (!enabled)
                continue;

            if (proxy.shadowCastingMode != source.shadowCastingMode)
                proxy.shadowCastingMode = source.shadowCastingMode;
            if (proxy.receiveShadows != source.receiveShadows)
                proxy.receiveShadows = source.receiveShadows;

            entry.PropertyBlock.Clear();
            source.GetPropertyBlock(entry.PropertyBlock);
            proxy.SetPropertyBlock(entry.PropertyBlock);

            if (entry.SourceMeshFilter != null &&
                entry.ProxyMeshFilter != null &&
                entry.ProxyMeshFilter.sharedMesh != entry.SourceMeshFilter.sharedMesh)
            {
                entry.ProxyMeshFilter.sharedMesh = entry.SourceMeshFilter.sharedMesh;
            }

            if (entry.SourceSkinned != null && entry.ProxySkinned != null)
                SynchronizeSkinnedMesh(entry.SourceSkinned, entry.ProxySkinned);
        }
    }

    private static void SynchronizeSkinnedMesh(
        SkinnedMeshRenderer source,
        SkinnedMeshRenderer proxy)
    {
        if (proxy.sharedMesh != source.sharedMesh)
            proxy.sharedMesh = source.sharedMesh;
        proxy.localBounds = source.localBounds;

        Mesh mesh = source.sharedMesh;
        if (mesh == null)
            return;
        for (int index = 0; index < mesh.blendShapeCount; index++)
        {
            float weight = source.GetBlendShapeWeight(index);
            if (proxy.GetBlendShapeWeight(index) != weight)
                proxy.SetBlendShapeWeight(index, weight);
        }
    }

    private static void DestroyProxies()
    {
        foreach (ProxyEntry entry in Proxies)
        {
            if (entry.Proxy == null)
                continue;
            entry.Proxy.enabled = false;
            UnityEngine.Object.Destroy(entry.Proxy.gameObject);
        }
        Proxies.Clear();
        _subjectIdentity = null;
        _primaryRoot = null;
        _secondaryRoot = null;
        _subjectDirty = true;
    }

    private static void RemoveCaptureMask()
    {
        if (_maskAdded && _maskProbe != null && ReflectionCapturePolicy.IsProxyLayer(_proxyLayer))
        {
            _maskProbe.cullingMask = ReflectionCapturePolicy.RemoveLayerFromMask(
                _maskProbe.cullingMask,
                _proxyLayer);
        }
        _maskManager = null;
        _maskProbe = null;
        _proxyLayer = -1;
        _maskAdded = false;
    }

    private static bool IsProxyRenderer(Renderer renderer)
        => renderer.gameObject.name == ProxyName &&
           (renderer.gameObject.hideFlags & HideFlags.HideAndDontSave) != 0;
}
