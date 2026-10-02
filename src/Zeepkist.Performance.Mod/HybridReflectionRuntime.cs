using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;

namespace ZeepCentraal.Optikist;

internal static class HybridReflectionRuntime
{
    private sealed class OverrideState
    {
        public ScreenSpaceReflections Settings = null!;
        public bool Enabled;
        public ScreenSpaceReflectionPreset Preset;
        public float Distance;
        public int Iterations;
        public float Thickness;
        public ScreenSpaceReflectionResolution Resolution;
        public bool Applied;
        public Camera Camera = null!;
        public DepthTextureMode AddedFlags;
        public void Restore()
        {
            if (!Applied || Settings == null) return;
            Settings.enabled.value = Enabled;
            Settings.preset.value = Preset;
            Settings.maximumMarchDistance.value = Distance;
            Settings.maximumIterationCount.value = Iterations;
            Settings.thickness.value = Thickness;
            Settings.resolution.value = Resolution;
            if (Camera != null) Camera.depthTextureMode &= ~AddedFlags;
            Applied = false;
        }
    }
    private static readonly Dictionary<PostProcessLayer, OverrideState> Overrides = new Dictionary<PostProcessLayer, OverrideState>();
    private static readonly AccessTools.FieldRef<PostProcessLayer, PostProcessResources> Resources =
        AccessTools.FieldRefAccess<PostProcessLayer, PostProcessResources>("m_Resources");
    private static bool _operational = true;
    internal static string Status { get; private set; } = "disabled";

    public static void VolumePrefix(PostProcessLayer __instance)
    {
        if (Overrides.TryGetValue(__instance, out var state)) state.Restore();
    }

    public static void VolumePostfix(PostProcessLayer __instance, Camera cam)
    {
        if (!_operational || !PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableScreenSpaceReflections || ReflectionSuppressionApi.IsSuppressed)
        { Status = "disabled"; return; }
        var manager = PlayerManager.Instance;
        if (manager == null || !ReferenceEquals(manager.cameraPlayer1, cam) || !cam.isActiveAndEnabled) return;
        try
        {
            var resources = Resources(__instance);
            bool supported = resources != null && HybridReflectionPolicy.SupportsScreenSpace(
                cam.actualRenderingPath == RenderingPath.DeferredShading,
                SystemInfo.supportsMotionVectors, SystemInfo.supportsComputeShaders,
                SystemInfo.copyTextureSupport != CopyTextureSupport.None,
                resources.shaders.screenSpaceReflections != null && resources.shaders.screenSpaceReflections.isSupported,
                resources.computeShaders.gaussianDownsample != null &&
                    resources.computeShaders.gaussianDownsample.HasKernel("KMain") &&
                    resources.computeShaders.gaussianDownsample.IsSupported(resources.computeShaders.gaussianDownsample.FindKernel("KMain")),
                cam.stereoEnabled);
            if (!supported) { Status = "unsupported; cubemap fallback"; return; }
            var settings = __instance.GetSettings<ScreenSpaceReflections>();
            if (!Overrides.TryGetValue(__instance, out var state)) Overrides[__instance] = state = new OverrideState();
            state.Settings = settings; state.Enabled = settings.enabled.value;
            state.Preset = settings.preset.value; state.Distance = settings.maximumMarchDistance.value;
            state.Iterations = settings.maximumIterationCount.value; state.Thickness = settings.thickness.value;
            state.Resolution = settings.resolution.value;
            state.Camera = cam; state.Applied = true;
            var required = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            state.AddedFlags = required & ~cam.depthTextureMode;
            cam.depthTextureMode |= required;
            settings.enabled.value = true;
            settings.preset.value = ScreenSpaceReflectionPreset.Medium;
            settings.maximumMarchDistance.value = 80;
            Status = "SSR medium; cubemap fallback";
        }
        catch (Exception exception)
        {
            Reset(); _operational = false;
            PerformanceRuntime.Logger.LogWarning($"Hybrid SSR disabled: {exception.Message}");
        }
    }

    public static void Reset()
    {
        foreach (var state in Overrides.Values) state.Restore();
        Overrides.Clear(); _operational = true; Status = "disabled";
        PlanarReflectionRuntime.Reset();
    }
}

// Call from main Unity thread. Register only finite, axis-aligned rooms matching actual walls.
public static class ReflectionVolumeApi
{
    private sealed class Volume : IDisposable
    {
        public Bounds Bounds;
        public void Dispose() => Volumes.Remove(this);
    }
    private static readonly List<Volume> Volumes = new List<Volume>(16);
    public static IDisposable Register(Bounds worldBounds)
    {
        if (!HybridReflectionPolicy.ValidVolume(worldBounds.size.x, worldBounds.size.y, worldBounds.size.z) ||
            !Finite(worldBounds.center)) throw new ArgumentException("Reflection room bounds must be finite and positive.", nameof(worldBounds));
        if (Volumes.Count >= 16) throw new InvalidOperationException("At most 16 reflection rooms can be registered.");
        var volume = new Volume { Bounds = worldBounds }; Volumes.Add(volume); return volume;
    }
    internal static bool TryGet(Vector3 position, out Bounds bounds)
    {
        bool found = false; bounds = default; float smallest = float.MaxValue;
        foreach (var volume in Volumes)
        {
            var size = volume.Bounds.size; float area = size.x * size.y * size.z;
            if (!volume.Bounds.Contains(position) || area >= smallest) continue;
            bounds = volume.Bounds; smallest = area; found = true;
        }
        return found;
    }
    internal static void Clear() => Volumes.Clear();
    private static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
}
