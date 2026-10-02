using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;

namespace ZeepCentraal.Optikist;

internal static class HybridReflectionRuntime
{
    internal struct ShaderLease
    {
        public PostProcessResources? Resources;
        public Shader? Original;
    }
    public static void RenderPrefix(PostProcessRenderContext context, out ShaderLease __state)
    {
        __state = default;
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections || ReflectionSuppressionApi.IsSuppressed) return;
        var shader = PlanarReflectionRuntime.PrepareForSsr(context.camera);
        if (shader == null || context.resources == null) return;
        __state = new ShaderLease { Resources = context.resources, Original = context.resources.shaders.screenSpaceReflections };
        context.resources.shaders.screenSpaceReflections = shader;
    }
    public static Exception? RenderFinalizer(Exception? __exception, ShaderLease __state)
    {
        if (__state.Resources != null) __state.Resources.shaders.screenSpaceReflections = __state.Original;
        return __exception;
    }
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
        public Camera? CapabilityCamera;
        public PostProcessResources? CapabilityResources;
        public Shader? CapabilityShader;
        public ComputeShader? CapabilityCompute;
        public Texture? CapabilityNoise;
        public RenderingPath CapabilityPath;
        public bool CapabilityStereo;
        public GraphicsDeviceType CapabilityDevice;
        public double CapabilityCheckedAt = double.NegativeInfinity;
        public string CapabilityFailure = string.Empty;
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
    private static bool _installed;
    internal static string Status { get; private set; } = "disabled";
    internal static RenderingPath CameraPath { get; private set; }
    internal static long Invocations { get; private set; }
    internal static int LastRenderFrame { get; private set; } = -1;

    public static void ConfigureModule(bool installed) { _installed = installed; TickStatus(); }
    public static void TickStatus()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableScreenSpaceReflections) SetStatus("disabled; native settings restored");
        else if (!_installed) SetStatus("patch unavailable; cubemap fallback");
        else if (!_operational) SetStatus("runtime failure; cubemap fallback");
        else if (ReflectionSuppressionApi.IsSuppressed) SetStatus("externally suppressed");
        else if (PlayerManager.Instance == null || PlayerManager.Instance.cameraPlayer1 == null) SetStatus("waiting for gameplay camera");
    }
    private static void SetStatus(string value)
    {
        if (Status == value) return;
        Status = value;
        PerformanceRuntime.Logger.LogInfo("Screen reflections: " + value);
    }
    public static void RenderPostfix(PostProcessRenderContext context)
    {
        if (PlayerManager.Instance == null || !ReferenceEquals(PlayerManager.Instance.cameraPlayer1, context.camera)) return;
        Invocations++; LastRenderFrame = Time.frameCount;
        if (PerformanceRuntime.Options.EnableScreenSpaceReflections) SetStatus("SSR commands queued; cubemap fallback");
    }

    public static void VolumePrefix(PostProcessLayer __instance)
    {
        if (Overrides.TryGetValue(__instance, out var state)) state.Restore();
    }

    public static void VolumePostfix(PostProcessLayer __instance, Camera cam)
    {
        if (!_installed || !_operational || !PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableScreenSpaceReflections || ReflectionSuppressionApi.IsSuppressed)
        { TickStatus(); return; }
        var manager = PlayerManager.Instance;
        if (manager == null || !ReferenceEquals(manager.cameraPlayer1, cam) || !cam.isActiveAndEnabled) return;
        try
        {
            var resources = Resources(__instance);
            CameraPath = cam.actualRenderingPath;
            if (!Overrides.TryGetValue(__instance, out var state)) Overrides[__instance] = state = new OverrideState();
            string failure = CachedFailure(state, cam, resources);
            if (failure.Length != 0) { SetStatus(failure + "; cubemap fallback"); return; }
            var settings = __instance.GetSettings<ScreenSpaceReflections>();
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
            if (LastRenderFrame < Time.frameCount - 1) SetStatus("SSR configured; awaiting renderer");
        }
        catch (Exception exception)
        {
            Reset(); _operational = false;
            PerformanceRuntime.Logger.LogWarning($"Hybrid SSR disabled: {exception.Message}");
            SetStatus("runtime failure; cubemap fallback");
        }
    }

    private static string Failure(Camera camera, PostProcessResources? resources)
    {
        if (camera.stereoEnabled) return "stereo unsupported";
        if (CameraPath != RenderingPath.DeferredShading) return "deferred rendering required";
        if (!SystemInfo.supportsMotionVectors) return "motion vectors unavailable";
        if (!SystemInfo.supportsComputeShaders) return "compute shaders unavailable";
        if (SystemInfo.copyTextureSupport == CopyTextureSupport.None) return "texture copy unavailable";
        if (resources == null) return "post-processing resources absent";
        var shader = resources.shaders.screenSpaceReflections;
        if (shader == null || !shader.isSupported || shader.passCount < 4) return "SSR shader absent or unsupported";
        var compute = resources.computeShaders.gaussianDownsample;
        if (compute == null || !compute.HasKernel("KMain") || !compute.IsSupported(compute.FindKernel("KMain"))) return "SSR downsample unavailable";
        if (resources.blueNoise256 == null || resources.blueNoise256.Length == 0 || resources.blueNoise256[0] == null) return "SSR noise texture absent";
        return string.Empty;
    }

    private static string CachedFailure(OverrideState state, Camera camera, PostProcessResources? resources)
    {
        Shader? shader = resources == null ? null : resources.shaders.screenSpaceReflections;
        ComputeShader? compute = resources == null ? null : resources.computeShaders.gaussianDownsample;
        Texture? noise = resources == null || resources.blueNoise256 == null || resources.blueNoise256.Length == 0 ? null : resources.blueNoise256[0];
        double now = Time.realtimeSinceStartup; var device = SystemInfo.graphicsDeviceType;
        if (!ReferenceEquals(state.CapabilityCamera, camera) || !ReferenceEquals(state.CapabilityResources, resources) ||
            !ReferenceEquals(state.CapabilityShader, shader) || !ReferenceEquals(state.CapabilityCompute, compute) ||
            !ReferenceEquals(state.CapabilityNoise, noise) || state.CapabilityPath != CameraPath || state.CapabilityStereo != camera.stereoEnabled ||
            state.CapabilityDevice != device || now < state.CapabilityCheckedAt || now - state.CapabilityCheckedAt >= 1)
        {
            state.CapabilityCamera = camera; state.CapabilityResources = resources; state.CapabilityShader = shader;
            state.CapabilityCompute = compute; state.CapabilityNoise = noise; state.CapabilityPath = CameraPath;
            state.CapabilityStereo = camera.stereoEnabled; state.CapabilityDevice = device; state.CapabilityCheckedAt = now;
            state.CapabilityFailure = Failure(camera, resources);
        }
        return state.CapabilityFailure;
    }

    public static void Reset()
    {
        foreach (var state in Overrides.Values) state.Restore();
        Overrides.Clear(); _operational = true; SetStatus("disabled; native settings restored");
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
