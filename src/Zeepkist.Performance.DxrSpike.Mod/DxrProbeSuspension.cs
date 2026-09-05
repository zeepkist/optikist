using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrProbeTakeover
{
    private static readonly FieldInfo? RealtimeProbeField = typeof(SkyboxManager).GetField(
        "reflectionProbe_realTime",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private readonly OwnedProbe _scripted = new OwnedProbe();
    private readonly OwnedProbe _realtime = new OwnedProbe();
    private readonly List<OwnedProbe> _additional = new List<OwnedProbe>();
    private SkyboxManager? _manager;
    private IDisposable? _performanceLease;
    private bool _loadedProbesCaptured;

    public bool IsActive { get; private set; }

    public void Enforce()
    {
        if (!IsActive)
        {
            _performanceLease = DxrPerformanceReflectionBridge.AcquireSuppression();
            IsActive = true;
        }

        SkyboxManager manager = SkyboxManager.Current;
        if (manager == null)
        {
            ReleaseProbes();
            return;
        }

        TrackManager(manager, false);
        if (!_loadedProbesCaptured)
        {
            CaptureLoadedProbes();
            _loadedProbesCaptured = true;
        }
        DisableProbes();
    }

    public void ObserveSkybox(SkyboxManager manager)
    {
        if (!IsActive || manager == null)
            return;
        TrackManager(manager, true);
        CaptureLoadedProbes();
        _loadedProbesCaptured = true;
        DisableProbes();
    }

    public bool Owns(ReflectionProbe probe)
    {
        if (!IsActive)
            return false;
        if (_scripted.Owns(probe) || _realtime.Owns(probe))
            return true;
        for (int index = 0; index < _additional.Count; index++)
        {
            if (_additional[index].Owns(probe))
                return true;
        }
        return false;
    }

    public void Restore()
    {
        ReleaseProbes();
        _performanceLease?.Dispose();
        _performanceLease = null;
        IsActive = false;
    }

    private void TrackManager(SkyboxManager manager, bool refreshDesiredState)
    {
        if (!ReferenceEquals(_manager, manager))
        {
            ReleaseProbes();
            _manager = manager;
        }

        ReflectionProbe? realtime = RealtimeProbeField?.GetValue(manager) as ReflectionProbe;
        _scripted.Track(manager.reflectionProbe, refreshDesiredState);
        _realtime.Track(realtime, refreshDesiredState);
    }

    private void ReleaseProbes()
    {
        _scripted.Restore();
        _realtime.Restore();
        for (int index = 0; index < _additional.Count; index++)
            _additional[index].Restore();
        _additional.Clear();
        _manager = null;
        _loadedProbesCaptured = false;
    }

    private void CaptureLoadedProbes()
    {
        ReflectionProbe[] probes = Resources.FindObjectsOfTypeAll<ReflectionProbe>();
        for (int index = 0; index < probes.Length; index++)
        {
            ReflectionProbe probe = probes[index];
            if (probe == null || !probe.gameObject.scene.IsValid() || Owns(probe))
                continue;
            var owned = new OwnedProbe();
            owned.Track(probe, false);
            _additional.Add(owned);
        }
    }

    private void DisableProbes()
    {
        _scripted.Disable(true);
        _realtime.Disable(true);
        for (int index = 0; index < _additional.Count; index++)
            _additional[index].Disable(false);
    }

    private sealed class OwnedProbe
    {
        private ReflectionProbe? _probe;
        private ProbeSnapshot _snapshot;
        private bool _captured;

        public bool Owns(ReflectionProbe probe) => _captured && ReferenceEquals(_probe, probe);

        public void Track(ReflectionProbe? probe, bool refreshDesiredState)
        {
            if (!ReferenceEquals(_probe, probe))
            {
                Restore();
                if (probe == null)
                    return;
                _probe = probe;
                _snapshot = ProbeSnapshot.Capture(probe);
                _captured = true;
                return;
            }

            if (refreshDesiredState && _captured && probe != null)
                _snapshot = _snapshot.RefreshAfterSkybox(probe);
        }

        public void Disable(bool deactivateGameObject)
        {
            ReflectionProbe? probe = _probe;
            if (!_captured || probe == null)
                return;
            if (probe.enabled)
                probe.enabled = false;
            if (deactivateGameObject && probe.gameObject.activeSelf)
                probe.gameObject.SetActive(false);
        }

        public void Restore()
        {
            ReflectionProbe? probe = _probe;
            if (_captured && probe != null)
                _snapshot.Restore(probe);
            _probe = null;
            _captured = false;
        }
    }

    private readonly struct ProbeSnapshot
    {
        private readonly bool _active;
        private readonly bool _enabled;
        private readonly ReflectionProbeMode _mode;
        private readonly ReflectionProbeRefreshMode _refreshMode;
        private readonly ReflectionProbeTimeSlicingMode _timeSlicingMode;
        private readonly Vector3 _position;
        private readonly Quaternion _rotation;
        private readonly Vector3 _scale;
        private readonly int _cullingMask;

        private ProbeSnapshot(
            bool active,
            bool enabled,
            ReflectionProbeMode mode,
            ReflectionProbeRefreshMode refreshMode,
            ReflectionProbeTimeSlicingMode timeSlicingMode,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale,
            int cullingMask)
        {
            _active = active;
            _enabled = enabled;
            _mode = mode;
            _refreshMode = refreshMode;
            _timeSlicingMode = timeSlicingMode;
            _position = position;
            _rotation = rotation;
            _scale = scale;
            _cullingMask = cullingMask;
        }

        public static ProbeSnapshot Capture(ReflectionProbe probe)
            => new ProbeSnapshot(
                probe.gameObject.activeSelf,
                probe.enabled,
                probe.mode,
                probe.refreshMode,
                probe.timeSlicingMode,
                probe.transform.position,
                probe.transform.rotation,
                probe.transform.localScale,
                probe.cullingMask);

        public ProbeSnapshot RefreshAfterSkybox(ReflectionProbe probe)
            => new ProbeSnapshot(
                probe.gameObject.activeSelf,
                _enabled,
                probe.mode,
                probe.refreshMode,
                probe.timeSlicingMode,
                probe.transform.position,
                probe.transform.rotation,
                probe.transform.localScale,
                probe.cullingMask);

        public void Restore(ReflectionProbe probe)
        {
            if (probe.gameObject.activeSelf)
                probe.gameObject.SetActive(false);
            probe.mode = _mode;
            probe.refreshMode = _refreshMode;
            probe.timeSlicingMode = _timeSlicingMode;
            probe.transform.position = _position;
            probe.transform.rotation = _rotation;
            probe.transform.localScale = _scale;
            probe.cullingMask = _cullingMask;
            probe.enabled = _enabled;
            if (probe.gameObject.activeSelf != _active)
                probe.gameObject.SetActive(_active);
        }
    }
}

internal sealed class DxrReflectionEnvironmentTakeover
{
    private readonly DxrOwnedState<float> _intensity = new DxrOwnedState<float>();
    private int _cameraId;

    public bool IsActive => _intensity.HasValue;

    public void Begin(Camera camera)
    {
        int cameraId = camera.GetInstanceID();
        if (_intensity.HasValue && _cameraId != cameraId)
            Restore();
        if (_intensity.TryCapture(RenderSettings.reflectionIntensity))
            _cameraId = cameraId;
        if (RenderSettings.reflectionIntensity != 0f)
            RenderSettings.reflectionIntensity = 0f;
    }

    public void Restore(Camera? camera = null)
    {
        if (camera != null && _cameraId != camera.GetInstanceID())
            return;
        if (_intensity.TryRelease(out float value))
            RenderSettings.reflectionIntensity = value;
        _cameraId = 0;
    }
}

internal sealed class DxrAmbientEnvironmentTakeover
{
    private AmbientSnapshot _snapshot;
    private int _cameraId;

    public bool IsActive { get; private set; }

    public void Begin(Camera camera)
    {
        int cameraId = camera.GetInstanceID();
        if (IsActive && _cameraId != cameraId)
            Restore();
        if (!IsActive)
        {
            _snapshot = AmbientSnapshot.Capture();
            _cameraId = cameraId;
            IsActive = true;
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.ambientSkyColor = Color.black;
        RenderSettings.ambientEquatorColor = Color.black;
        RenderSettings.ambientGroundColor = Color.black;
        RenderSettings.ambientIntensity = 0f;
    }

    public void Restore(Camera? camera = null)
    {
        if (!IsActive || (camera != null && _cameraId != camera.GetInstanceID()))
            return;
        _snapshot.Restore();
        _cameraId = 0;
        IsActive = false;
    }

    private readonly struct AmbientSnapshot
    {
        private readonly AmbientMode _mode;
        private readonly Color _light;
        private readonly Color _sky;
        private readonly Color _equator;
        private readonly Color _ground;
        private readonly float _intensity;

        private AmbientSnapshot(
            AmbientMode mode,
            Color light,
            Color sky,
            Color equator,
            Color ground,
            float intensity)
        {
            _mode = mode;
            _light = light;
            _sky = sky;
            _equator = equator;
            _ground = ground;
            _intensity = intensity;
        }

        public static AmbientSnapshot Capture()
            => new AmbientSnapshot(
                RenderSettings.ambientMode,
                RenderSettings.ambientLight,
                RenderSettings.ambientSkyColor,
                RenderSettings.ambientEquatorColor,
                RenderSettings.ambientGroundColor,
                RenderSettings.ambientIntensity);

        public void Restore()
        {
            RenderSettings.ambientMode = _mode;
            RenderSettings.ambientLight = _light;
            RenderSettings.ambientSkyColor = _sky;
            RenderSettings.ambientEquatorColor = _equator;
            RenderSettings.ambientGroundColor = _ground;
            RenderSettings.ambientIntensity = _intensity;
        }
    }
}

internal static class DxrPerformanceReflectionBridge
{
    private const string ApiTypeName =
        "ZeepCentraal.ZeepkistPerformance.ReflectionSuppressionApi, ZeepCentraal.ZeepkistPerformance";
    private const string RuntimeTypeName =
        "ZeepCentraal.ZeepkistPerformance.ReflectionRuntime, ZeepCentraal.ZeepkistPerformance";

    private static bool _resolved;
    private static MethodInfo? _acquire;
    private static MethodInfo? _renderScriptedProbe;

    public static IDisposable? AcquireSuppression()
    {
        Resolve();
        try
        {
            return _acquire?.Invoke(null, new object[] { Plugin.PluginGuid }) as IDisposable;
        }
        catch
        {
            return null;
        }
    }

    public static int RenderScriptedProbe(ReflectionProbe probe)
    {
        Resolve();
        if (_renderScriptedProbe != null)
        {
            try
            {
                object? result = _renderScriptedProbe.Invoke(null, new object[] { probe });
                if (result is int renderId)
                    return renderId;
            }
            catch
            {
                // Skybox transitions are rare; direct vanilla rendering is safest fallback.
            }
        }
        return probe.RenderProbe();
    }

    private static void Resolve()
    {
        if (_resolved)
            return;
        _resolved = true;
        Type? api = Type.GetType(ApiTypeName, false);
        _acquire = api?.GetMethod("Acquire", BindingFlags.Public | BindingFlags.Static);
        Type? runtime = Type.GetType(RuntimeTypeName, false);
        _renderScriptedProbe = runtime?.GetMethod(
            "RenderScriptedProbe",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
    }
}

[HarmonyPatch(typeof(SkyboxManager), nameof(SkyboxManager.SetToSkybox))]
[HarmonyAfter("zeepcentraal.zeepkist.performance")]
internal static class DxrReflectionProbePatches
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void ObserveSkybox(SkyboxManager __instance)
        => DxrRuntimeV2.ObserveSkybox(__instance);

    [HarmonyTranspiler]
    [HarmonyPriority(Priority.Last)]
    private static IEnumerable<CodeInstruction> SuppressScriptedProbeRender(IEnumerable<CodeInstruction> source)
    {
        MethodInfo directRender = AccessTools.Method(
            typeof(ReflectionProbe),
            nameof(ReflectionProbe.RenderProbe),
            Type.EmptyTypes);
        Type? performanceRuntime = AccessTools.TypeByName("ZeepCentraal.ZeepkistPerformance.ReflectionRuntime");
        MethodInfo? guardedRender = performanceRuntime == null
            ? null
            : AccessTools.Method(performanceRuntime, "RenderScriptedProbe");
        MethodInfo replacement = AccessTools.Method(
            typeof(DxrReflectionProbePatches),
            nameof(RenderScriptedProbe));

        foreach (CodeInstruction instruction in source)
        {
            if (instruction.Calls(directRender) || (guardedRender != null && instruction.Calls(guardedRender)))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
            }
            yield return instruction;
        }
    }

    private static int RenderScriptedProbe(ReflectionProbe probe)
        => DxrRuntimeV2.ShouldSuppressProbeRender(probe)
            ? -1
            : DxrPerformanceReflectionBridge.RenderScriptedProbe(probe);
}

[HarmonyPatch(typeof(ReflectionProbeBaker), "Update")]
internal static class DxrReflectionProbeBakerPatch
{
    [HarmonyPrefix]
    private static bool SuppressOwnedProbeRender(ReflectionProbeBaker __instance)
        => __instance == null || __instance.refProbe == null ||
           !DxrRuntimeV2.ShouldSuppressProbeRender(__instance.refProbe);
}
