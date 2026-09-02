using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class ReflectionRuntime
{
    private sealed class ScriptedProbeState
    {
        public int RenderId = -1;
        public bool TimeSlicingChanged;
        public ReflectionProbeTimeSlicingMode OriginalTimeSlicing;
    }

    private sealed class ManagerState
    {
        public readonly ReflectionUpdateScheduler Scheduler = new ReflectionUpdateScheduler();
        public bool Throttling;
        public bool Force = true;
        public int RenderId = -1;
        public ReflectionProbeRefreshMode OriginalRefresh;
        public ReflectionProbeTimeSlicingMode OriginalTimeSlicing;
    }

    private struct RendererOverride
    {
        public Renderer Renderer;
        public ReflectionProbeUsage ReflectionProbeUsage;
    }

    private struct LayerOverride
    {
        public GameObject GameObject;
        public int Layer;
    }

    private static readonly ConditionalWeakTable<ReflectionProbe, ScriptedProbeState> ScriptedStates =
        new ConditionalWeakTable<ReflectionProbe, ScriptedProbeState>();
    private static readonly ConditionalWeakTable<SkyboxManager, ManagerState> ManagerStates =
        new ConditionalWeakTable<SkyboxManager, ManagerState>();
    private static readonly HashSet<SkyboxManager> Managers = new HashSet<SkyboxManager>();
    private static readonly HashSet<ReflectionProbe> ScriptedProbes = new HashSet<ReflectionProbe>();
    private static readonly HashSet<Cubemap> OwnedCubemaps = new HashSet<Cubemap>();
    private static readonly Dictionary<SkyboxManager, Cubemap> ManagerCubemaps = new Dictionary<SkyboxManager, Cubemap>();
    private static readonly List<Renderer> LocalRenderers = new List<Renderer>(128);
    private static readonly List<GameObject> LocalRendererObjects = new List<GameObject>(128);
    private static readonly HashSet<GameObject> LocalRendererObjectSet = new HashSet<GameObject>();
    private static readonly List<RendererOverride> RendererOverrides = new List<RendererOverride>(128);
    private static readonly List<LayerOverride> LayerOverrides = new List<LayerOverride>(128);

    private static readonly FieldInfo RealtimeProbeField = RequireField(typeof(SkyboxManager), "reflectionProbe_realTime");
    private static readonly FieldInfo NeedNewCubemapField = RequireField(typeof(SkyboxManager), "needNewCubemap");
    private static readonly FieldInfo IsSplitscreenField = RequireField(typeof(SkyboxManager), "isSplitscreen");
    private static int _lastResolution = 2048;
    private static SetupCar? _localPlayer;
    private static bool _localRendererCacheDirty = true;
    private static bool _cameraCallbacksSubscribed;
    private static bool _captureCallbacksOperational = true;
    private static bool _captureActive;
    private static Camera? _captureCamera;
    private static Vector3 _captureCameraOriginalPosition;

    public static void Initialize()
    {
        if (_cameraCallbacksSubscribed)
            return;

        Camera.onPreCull += OnCameraPreCull;
        Camera.onPostRender += OnCameraPostRender;
        _cameraCallbacksSubscribed = true;
    }

    public static bool BeforeSetRealtimePosition(SkyboxManager manager, Vector3 position)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableReflectionStateGuards)
            return true;
        ReflectionProbe probe = GetRealtimeProbe(manager);
        if (probe == null || !probe.gameObject.activeInHierarchy)
            return false;
        return probe.transform.position != position;
    }

    public static int RenderScriptedProbe(ReflectionProbe probe)
    {
        if (probe == null)
            return -1;
        if (!PerformanceRuntime.Active)
            return probe.RenderProbe();

        ScriptedProbeState state = ScriptedStates.GetOrCreateValue(probe);
        ScriptedProbes.Add(probe);
        if (PerformanceRuntime.Options.EnableReflectionStateGuards &&
            state.RenderId >= 0 &&
            !probe.IsFinishedRendering(state.RenderId))
        {
            return state.RenderId;
        }

        ApplyScriptedTimeSlicing(probe, state);
        state.RenderId = probe.RenderProbe();
        return state.RenderId;
    }

    public static Cubemap CreateOwnedCubemap(int requestedResolution, TextureFormat format, int mipCount)
    {
        int resolution = PerformanceRuntime.Active
            ? PerformanceRuntime.Options.ReflectedSkyCubemapResolution
            : requestedResolution;
        var cubemap = new Cubemap(resolution, format, mipCount);
        if (PerformanceRuntime.Active)
            OwnedCubemaps.Add(cubemap);
        return cubemap;
    }

    public static void ObserveSkybox(SkyboxManager manager)
    {
        Managers.Add(manager);
        ManagerState state = ManagerStates.GetOrCreateValue(manager);
        state.Force = true;

        if (manager.cubemap != null && OwnedCubemaps.Contains(manager.cubemap))
        {
            if (ManagerCubemaps.TryGetValue(manager, out Cubemap previous) &&
                previous != null &&
                previous != manager.cubemap &&
                PerformanceRuntime.Options.EnableOwnedCubemapCleanup)
            {
                OwnedCubemaps.Remove(previous);
                UnityEngine.Object.Destroy(previous);
            }
            ManagerCubemaps[manager] = manager.cubemap;
        }

        if (state.Throttling)
        {
            ReflectionProbe probe = GetRealtimeProbe(manager);
            if (probe != null)
                state.OriginalTimeSlicing = probe.timeSlicingMode;
        }
    }

    public static void Tick()
    {
        RefreshLocalPlayerOwner(GetLocalPlayer());
        if (!PerformanceRuntime.Active)
            return;
        foreach (SkyboxManager manager in Managers)
        {
            if (manager != null)
                TickManager(manager);
        }
    }

    public static void OnOptionsChanged()
    {
        PerformanceRuntime.Options.Normalize();
        _captureCallbacksOperational = true;
        _localRendererCacheDirty = true;
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableCameraOriginRacerReflections)
            RestoreCaptureOverride();

        foreach (SkyboxManager manager in Managers)
        {
            if (manager == null || !ManagerStates.TryGetValue(manager, out ManagerState state))
                continue;
            state.Force = true;
            state.Scheduler.Reset();
        }

        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableRealtimeProbeThrottling)
            RestoreRealtimeModes();
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableScriptedProbeTimeSlicing)
            RestoreScriptedModes();

        int resolution = PerformanceRuntime.Options.ReflectedSkyCubemapResolution;
        if (PerformanceRuntime.Active && resolution != _lastResolution)
        {
            _lastResolution = resolution;
            SkyboxManager manager = SkyboxManager.Current;
            if (manager != null &&
                PlayerManager.Instance != null &&
                PlayerManager.Instance.instellingen.Settings.v16_realtime_reflections)
            {
                NeedNewCubemapField.SetValue(manager, true);
                manager.SetToSkybox(manager.current, true, manager.GetCurrentCustomSkybox(), true);
            }
        }
    }

    public static void SceneUnloaded()
    {
        RestoreCaptureOverride();
        ClearLocalRendererCache();
        _captureCallbacksOperational = true;
        CleanupDeadOwners();
    }

    public static void InvalidateLocalRendererCache(SetupCar setup)
    {
        if (ReferenceEquals(_localPlayer, setup))
            _localRendererCacheDirty = true;
    }

    public static void Shutdown()
    {
        RestoreCaptureOverride();
        if (_cameraCallbacksSubscribed)
        {
            Camera.onPreCull -= OnCameraPreCull;
            Camera.onPostRender -= OnCameraPostRender;
            _cameraCallbacksSubscribed = false;
        }
        RestoreRealtimeModes();
        RestoreScriptedModes();
        CleanupDeadOwners();
        ClearLocalRendererCache();
        Managers.Clear();
        ScriptedProbes.Clear();
        OwnedCubemaps.Clear();
        ManagerCubemaps.Clear();
    }

    private static void TickManager(SkyboxManager manager)
    {
        ReflectionProbe probe = GetRealtimeProbe(manager);
        if (probe == null)
            return;
        ManagerState state = ManagerStates.GetOrCreateValue(manager);
        bool enabled = PerformanceRuntime.Options.EnableRealtimeProbeThrottling;
        if (!enabled)
        {
            RestoreRealtimeMode(probe, state);
            return;
        }

        if (!state.Throttling)
        {
            state.Throttling = true;
            state.OriginalRefresh = probe.refreshMode;
            state.OriginalTimeSlicing = probe.timeSlicingMode;
            state.Force = true;
            state.Scheduler.Reset();
        }

        if (probe.refreshMode != ReflectionProbeRefreshMode.ViaScripting)
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        ReflectionProbeTimeSlicingMode desiredTimeSlicing = PerformanceRuntime.Options.EnableScriptedProbeTimeSlicing
            ? ReflectionProbeTimeSlicingMode.IndividualFaces
            : state.OriginalTimeSlicing;
        if (probe.timeSlicingMode != desiredTimeSlicing)
            probe.timeSlicingMode = desiredTimeSlicing;

        if (!probe.gameObject.activeInHierarchy ||
            (bool)IsSplitscreenField.GetValue(manager) ||
            PlayerManager.Instance == null ||
            !PlayerManager.Instance.instellingen.Settings.v16_realtime_reflections)
        {
            return;
        }

        bool finished = state.RenderId < 0 || probe.IsFinishedRendering(state.RenderId);
        Vector3 position = GetSchedulingPosition(probe);
        double now = Time.realtimeSinceStartup;
        if (!state.Scheduler.ShouldRender(
                now,
                position.x,
                position.y,
                position.z,
                PerformanceRuntime.Options.RealtimeProbeUpdatesPerSecond,
                PerformanceRuntime.Options.RealtimeProbeMovementThreshold,
                state.Force,
                finished))
        {
            return;
        }

        state.RenderId = probe.RenderProbe();
        state.Scheduler.MarkRendered(now, position.x, position.y, position.z);
        state.Force = false;
    }

    private static void OnCameraPreCull(Camera camera)
    {
        if (_captureActive)
            RestoreCaptureOverride();
        if (!_captureCallbacksOperational ||
            !PerformanceRuntime.Active ||
            !PerformanceRuntime.Options.EnableCameraOriginRacerReflections ||
            camera == null ||
            camera.cameraType != CameraType.Reflection)
        {
            return;
        }

        try
        {
            bool targetReflectionCamera = TryGetRealtimeProbeCamera(camera, out SkyboxManager manager, out ReflectionProbe probe);
            PlayerManager playerManager = PlayerManager.Instance;
            bool realtimeReflectionsEnabled = playerManager != null &&
                playerManager.instellingen != null &&
                playerManager.instellingen.Settings.v16_realtime_reflections;
            bool splitScreen = targetReflectionCamera && (bool)IsSplitscreenField.GetValue(manager);
            bool activeCameraAvailable = TryGetActivePlayerCamera(out Camera activeCamera);
            SetupCar? localPlayer = GetLocalPlayer();

            if (!ReflectionCapturePolicy.ShouldUseCameraOrigin(
                    PerformanceRuntime.Active,
                    PerformanceRuntime.Options.EnableCameraOriginRacerReflections,
                    realtimeReflectionsEnabled,
                    splitScreen,
                    targetReflectionCamera && probe.gameObject.activeInHierarchy,
                    activeCameraAvailable,
                    localPlayer != null,
                    targetReflectionCamera))
            {
                return;
            }

            RefreshLocalPlayerOwner(localPlayer);
            EnsureLocalRendererCache();
            BeginCaptureOverride(camera, activeCamera.transform.position);
        }
        catch (Exception exception)
        {
            RestoreCaptureOverride();
            _captureCallbacksOperational = false;
            PerformanceRuntime.Logger.LogWarning(
                $"Camera-origin racer reflections disabled until scene/options refresh: {exception}");
        }
    }

    private static void OnCameraPostRender(Camera camera)
    {
        if (_captureActive && camera == _captureCamera)
            RestoreCaptureOverride();
    }

    private static void BeginCaptureOverride(Camera camera, Vector3 capturePosition)
    {
        _captureCamera = camera;
        _captureCameraOriginalPosition = camera.transform.position;
        _captureActive = true;

        camera.transform.position = capturePosition;
        camera.ResetWorldToCameraMatrix();

        int captureLayer = GetCaptureLayer(camera.cullingMask);
        if (captureLayer < 0)
            return;

        foreach (GameObject gameObject in LocalRendererObjects)
        {
            if (gameObject == null || (camera.cullingMask & (1 << gameObject.layer)) != 0)
                continue;
            LayerOverrides.Add(new LayerOverride
            {
                GameObject = gameObject,
                Layer = gameObject.layer,
            });
            gameObject.layer = captureLayer;
        }

        foreach (Renderer renderer in LocalRenderers)
        {
            if (renderer == null || renderer.reflectionProbeUsage == ReflectionProbeUsage.Off)
                continue;
            RendererOverrides.Add(new RendererOverride
            {
                Renderer = renderer,
                ReflectionProbeUsage = renderer.reflectionProbeUsage,
            });
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
    }

    private static void RestoreCaptureOverride()
    {
        for (int index = RendererOverrides.Count - 1; index >= 0; index--)
        {
            RendererOverride state = RendererOverrides[index];
            if (state.Renderer != null)
                state.Renderer.reflectionProbeUsage = state.ReflectionProbeUsage;
        }
        RendererOverrides.Clear();

        for (int index = LayerOverrides.Count - 1; index >= 0; index--)
        {
            LayerOverride state = LayerOverrides[index];
            if (state.GameObject != null)
                state.GameObject.layer = state.Layer;
        }
        LayerOverrides.Clear();

        if (_captureCamera != null)
        {
            _captureCamera.transform.position = _captureCameraOriginalPosition;
            _captureCamera.ResetWorldToCameraMatrix();
        }
        _captureCamera = null;
        _captureActive = false;
    }

    private static bool TryGetRealtimeProbeCamera(
        Camera camera,
        out SkyboxManager matchingManager,
        out ReflectionProbe matchingProbe)
    {
        matchingManager = null!;
        matchingProbe = null!;
        if (camera == null || camera.cameraType != CameraType.Reflection)
            return false;

        foreach (SkyboxManager manager in Managers)
        {
            if (manager == null)
                continue;
            ReflectionProbe probe = GetRealtimeProbe(manager);
            if (probe == null)
                continue;

            bool targetTextureMatches = probe.realtimeTexture != null && camera.targetTexture == probe.realtimeTexture;
            bool realtimePositionMatches =
                (camera.transform.position - probe.transform.position).sqrMagnitude <= 0.0001f;
            bool staticPositionMatches = manager.reflectionProbe != null &&
                (camera.transform.position - manager.reflectionProbe.transform.position).sqrMagnitude <= 0.0001f;
            if (!targetTextureMatches && (!realtimePositionMatches || staticPositionMatches))
                continue;

            matchingManager = manager;
            matchingProbe = probe;
            return true;
        }

        return false;
    }

    private static bool TryGetActivePlayerCamera(out Camera camera)
    {
        camera = null!;
        PlayerManager playerManager = PlayerManager.Instance;
        if (playerManager == null ||
            playerManager.cameraPlayer1 == null ||
            !playerManager.cameraPlayer1.isActiveAndEnabled)
        {
            return false;
        }

        camera = playerManager.cameraPlayer1;
        return true;
    }

    private static SetupCar? GetLocalPlayer()
    {
        PlayerManager playerManager = PlayerManager.Instance;
        if (playerManager == null ||
            playerManager.currentMaster == null ||
            playerManager.currentMaster.carSetups == null ||
            playerManager.currentMaster.carSetups.Count == 0)
        {
            return null;
        }

        return playerManager.currentMaster.carSetups[0];
    }

    private static Vector3 GetSchedulingPosition(ReflectionProbe probe)
    {
        if (PerformanceRuntime.Options.EnableCameraOriginRacerReflections &&
            GetLocalPlayer() != null &&
            TryGetActivePlayerCamera(out Camera camera))
        {
            return camera.transform.position;
        }

        return probe.transform.position;
    }

    private static void RefreshLocalPlayerOwner(SetupCar? localPlayer)
    {
        if (ReferenceEquals(_localPlayer, localPlayer))
            return;

        RestoreCaptureOverride();
        _localPlayer = localPlayer;
        _localRendererCacheDirty = true;
        LocalRenderers.Clear();
        LocalRendererObjects.Clear();
        LocalRendererObjectSet.Clear();
    }

    private static void EnsureLocalRendererCache()
    {
        if (!_localRendererCacheDirty || _localPlayer == null)
            return;

        LocalRenderers.Clear();
        LocalRendererObjects.Clear();
        LocalRendererObjectSet.Clear();
        Renderer[] renderers = _localPlayer.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer renderer in renderers)
        {
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                continue;
            LocalRenderers.Add(renderer);
            if (LocalRendererObjectSet.Add(renderer.gameObject))
                LocalRendererObjects.Add(renderer.gameObject);
        }
        _localRendererCacheDirty = false;
    }

    private static void ClearLocalRendererCache()
    {
        _localPlayer = null;
        _localRendererCacheDirty = true;
        LocalRenderers.Clear();
        LocalRendererObjects.Clear();
        LocalRendererObjectSet.Clear();
    }

    private static int GetCaptureLayer(int cullingMask)
    {
        for (int layer = 0; layer < 32; layer++)
        {
            if ((cullingMask & (1 << layer)) != 0)
                return layer;
        }
        return -1;
    }

    private static void ApplyScriptedTimeSlicing(ReflectionProbe probe, ScriptedProbeState state)
    {
        if (PerformanceRuntime.Options.EnableScriptedProbeTimeSlicing)
        {
            if (!state.TimeSlicingChanged)
            {
                state.OriginalTimeSlicing = probe.timeSlicingMode;
                state.TimeSlicingChanged = true;
            }
            if (probe.timeSlicingMode != ReflectionProbeTimeSlicingMode.IndividualFaces)
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        }
        else if (state.TimeSlicingChanged)
        {
            probe.timeSlicingMode = state.OriginalTimeSlicing;
            state.TimeSlicingChanged = false;
        }
    }

    private static void RestoreRealtimeModes()
    {
        foreach (SkyboxManager manager in Managers)
        {
            if (manager == null || !ManagerStates.TryGetValue(manager, out ManagerState state))
                continue;
            ReflectionProbe probe = GetRealtimeProbe(manager);
            if (probe != null)
                RestoreRealtimeMode(probe, state);
        }
    }

    private static void RestoreRealtimeMode(ReflectionProbe probe, ManagerState state)
    {
        if (!state.Throttling)
            return;
        probe.refreshMode = state.OriginalRefresh;
        probe.timeSlicingMode = state.OriginalTimeSlicing;
        state.Throttling = false;
        state.RenderId = -1;
        state.Scheduler.Reset();
    }

    private static void RestoreScriptedModes()
    {
        foreach (ReflectionProbe probe in ScriptedProbes)
        {
            if (probe != null && ScriptedStates.TryGetValue(probe, out ScriptedProbeState state) && state.TimeSlicingChanged)
            {
                probe.timeSlicingMode = state.OriginalTimeSlicing;
                state.TimeSlicingChanged = false;
            }
        }
    }

    private static void CleanupDeadOwners()
    {
        var remove = new List<SkyboxManager>();
        foreach (KeyValuePair<SkyboxManager, Cubemap> pair in ManagerCubemaps)
        {
            if (pair.Key != null)
                continue;
            if (PerformanceRuntime.Options.EnableOwnedCubemapCleanup && pair.Value != null)
                UnityEngine.Object.Destroy(pair.Value);
            OwnedCubemaps.Remove(pair.Value!);
            remove.Add(pair.Key!);
        }
        foreach (SkyboxManager manager in remove)
            ManagerCubemaps.Remove(manager);
        Managers.RemoveWhere(value => value == null);
        ScriptedProbes.RemoveWhere(value => value == null);
    }

    private static ReflectionProbe GetRealtimeProbe(SkyboxManager manager)
        => (ReflectionProbe)RealtimeProbeField.GetValue(manager);

    private static FieldInfo RequireField(Type type, string name)
        => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ??
           throw new MissingFieldException(type.FullName, name);
}

internal static class ReflectionPatches
{
    public static void LocalCarSetupPostfix(SetupCar __instance)
        => ReflectionRuntime.InvalidateLocalRendererCache(__instance);

    public static bool SetRealtimePositionPrefix(SkyboxManager __instance, Vector3 position)
        => ReflectionRuntime.BeforeSetRealtimePosition(__instance, position);

    public static void SetToSkyboxPostfix(SkyboxManager __instance)
        => ReflectionRuntime.ObserveSkybox(__instance);

    public static void SkyboxUpdatePostfix(SkyboxManager __instance)
        => ReflectionRuntime.ObserveSkybox(__instance);

    public static IEnumerable<CodeInstruction> SetToSkyboxTranspiler(IEnumerable<CodeInstruction> source)
    {
        var instructions = new List<CodeInstruction>(source);
        ConstructorInfo cubemapConstructor = AccessTools.Constructor(
            typeof(Cubemap),
            new[] { typeof(int), typeof(TextureFormat), typeof(int) });
        MethodInfo cubemapFactory = AccessTools.Method(typeof(ReflectionRuntime), nameof(ReflectionRuntime.CreateOwnedCubemap));
        MethodInfo renderProbe = AccessTools.Method(typeof(ReflectionProbe), nameof(ReflectionProbe.RenderProbe), Type.EmptyTypes);
        MethodInfo guardedRender = AccessTools.Method(typeof(ReflectionRuntime), nameof(ReflectionRuntime.RenderScriptedProbe));
        int cubemapCount = 0;
        int renderCount = 0;

        for (int index = 0; index < instructions.Count; index++)
        {
            CodeInstruction instruction = instructions[index];
            if (instruction.opcode == OpCodes.Newobj &&
                Equals(instruction.operand, cubemapConstructor) &&
                index >= 3 &&
                instructions[index - 3].LoadsConstant(2048))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = cubemapFactory;
                cubemapCount++;
            }
            else if (instruction.Calls(renderProbe))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = guardedRender;
                renderCount++;
            }
        }

        if (cubemapCount != 2 || renderCount != 1)
            throw new InvalidOperationException($"SkyboxManager.SetToSkybox pattern mismatch: cubemaps={cubemapCount}, renders={renderCount}.");
        return instructions;
    }
}
