using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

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
        public bool ModesCaptured;
        public bool Throttling;
        public bool CameraFollowing;
        public bool HasVanillaPosition;
        public bool Force = true;
        public int RenderId = -1;
        public Vector3 VanillaPosition;
        public ReflectionCapturePipeline? Pipeline;
        public int CaptureStartedFrame;
        public ReflectionProbeRefreshMode OriginalRefresh;
        public ReflectionProbeTimeSlicingMode OriginalTimeSlicing;
    }

    private static readonly ConditionalWeakTable<ReflectionProbe, ScriptedProbeState> ScriptedStates =
        new ConditionalWeakTable<ReflectionProbe, ScriptedProbeState>();
    private static readonly ConditionalWeakTable<SkyboxManager, ManagerState> ManagerStates =
        new ConditionalWeakTable<SkyboxManager, ManagerState>();
    private static readonly HashSet<SkyboxManager> Managers = new HashSet<SkyboxManager>();
    private static readonly HashSet<ReflectionProbe> ScriptedProbes = new HashSet<ReflectionProbe>();
    private static readonly HashSet<Cubemap> OwnedCubemaps = new HashSet<Cubemap>();
    private static readonly Dictionary<SkyboxManager, Cubemap> ManagerCubemaps =
        new Dictionary<SkyboxManager, Cubemap>();

    private static FieldInfo RealtimeProbeField = null!;
    private static FieldInfo NeedNewCubemapField = null!;
    private static AccessTools.FieldRef<SkyboxManager, bool> IsSplitscreen = null!;

    internal static void Prepare()
    {
        RealtimeProbeField = RequireField(typeof(SkyboxManager), "reflectionProbe_realTime");
        NeedNewCubemapField = RequireField(typeof(SkyboxManager), "needNewCubemap");
        IsSplitscreen = AccessTools.FieldRefAccess<SkyboxManager, bool>("isSplitscreen");
    }

    private static int _lastResolution = 2048;
    private static bool _beforeRenderSubscribed;
    private static bool _cameraFollowerOperational = true;
    private static readonly FrameTiming[] GpuTimings = new FrameTiming[1];
    private static ReflectionLatencyBudget _latencyBudget = new ReflectionLatencyBudget();
    internal static double LastCaptureLatencyMs { get; private set; }
    internal static int CompletedCaptures { get; private set; }

    public static void Initialize()
    {
        if (_beforeRenderSubscribed)
            return;

        _cameraFollowerOperational = true;
        _latencyBudget = new ReflectionLatencyBudget();
        Application.onBeforeRender += OnBeforeRender;
        _beforeRenderSubscribed = true;
    }

    public static bool BeforeSetRealtimePosition(SkyboxManager manager, ref Vector3 position)
    {
        Managers.Add(manager);
        ManagerState state = ManagerStates.GetOrCreateValue(manager);
        state.VanillaPosition = position;
        state.HasVanillaPosition = true;

        if (ReflectionSuppressionApi.IsSuppressed)
            return true;

        ReflectionProbe? probe = GetRealtimeProbe(manager);
        if (probe != null && TryGetCameraFollowState(manager, probe, out Camera camera))
        {
            state.CameraFollowing = true;
            // Published origin belongs to completed cubemap. Only capture worker follows camera.
            return false;
        }

        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableReflectionStateGuards)
            return true;
        if (probe == null || !probe.gameObject.activeInHierarchy)
            return false;
        return probe.transform.position != position;
    }

    public static int RenderScriptedProbe(ReflectionProbe probe)
    {
        if (probe == null)
            return -1;
        if (ReflectionSuppressionApi.IsSuppressed)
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
        state.Scheduler.Reset();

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

        if (ReflectionSuppressionApi.IsSuppressed)
        {
            ReflectionRacerProxyRuntime.Clear();
            return;
        }

        ReflectionProbe? probe = GetRealtimeProbe(manager);
        if (probe == null)
            return;

        if (!state.CameraFollowing)
        {
            state.VanillaPosition = probe.transform.position;
            state.HasVanillaPosition = true;
        }
        if (state.ModesCaptured)
        {
            // SetToSkybox changes time slicing, never refresh mode. Current refresh mode is ours.
            state.OriginalTimeSlicing = probe.timeSlicingMode;
        }
        state.Pipeline?.ObserveVanillaSize(probe.size);
        RetirePipeline(state);

        bool cameraFollowing = TryGetCameraFollowState(manager, probe, out _);
        if (cameraFollowing)
        {
            ReflectionRacerProxyRuntime.ReapplyMask(manager, probe);
        }
        else
        {
            RestoreCameraPosition(probe, state);
            ReflectionRacerProxyRuntime.Clear();
        }
        ApplyManagerModes(probe, state, cameraFollowing);
    }

    public static void Tick()
    {
        ReflectionCapturePipeline.PollRetired();
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableLowLatencyReflections)
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, GpuTimings) > 0)
                _latencyBudget.Observe(GpuTimings[0].cpuTimePresentCalled, GpuTimings[0].gpuFrameTime,
                    PerformanceRuntime.Options.ReflectionGpuFrameBudgetMs, Time.realtimeSinceStartup);
        }
        if (ReflectionSuppressionApi.IsSuppressed)
        {
            ReflectionRacerProxyRuntime.Clear();
            return;
        }

        bool anyCameraFollowing = false;
        foreach (SkyboxManager manager in Managers)
        {
            if (manager == null)
                continue;
            ReflectionProbe? probe = GetRealtimeProbe(manager);
            if (probe == null)
                continue;

            ManagerState state = ManagerStates.GetOrCreateValue(manager);
            bool cameraFollowing = TryGetCameraFollowState(manager, probe, out _);
            anyCameraFollowing |= cameraFollowing;
            if (!cameraFollowing)
                RestoreCameraPosition(probe, state);
            ApplyManagerModes(probe, state, cameraFollowing);
        }

        if (!anyCameraFollowing)
            ReflectionRacerProxyRuntime.Clear();
    }

    public static void OnOptionsChanged()
    {
        PerformanceRuntime.Options.Normalize();
        _cameraFollowerOperational = true;
        _latencyBudget = new ReflectionLatencyBudget();
        ReflectionRacerProxyRuntime.Clear();
        ReflectionRacerProxyRuntime.ResetWarning();

        if (ReflectionSuppressionApi.IsSuppressed)
            return;

        bool anyCameraFollowing = false;
        foreach (SkyboxManager manager in Managers)
        {
            if (manager == null)
                continue;
            ReflectionProbe? probe = GetRealtimeProbe(manager);
            if (probe == null)
                continue;

            ManagerState state = ManagerStates.GetOrCreateValue(manager);
            RetirePipeline(state);
            state.Force = true;
            state.RenderId = -1;
            state.Scheduler.Reset();
            bool cameraFollowing = TryGetCameraFollowState(manager, probe, out _);
            anyCameraFollowing |= cameraFollowing;
            if (!cameraFollowing)
                RestoreCameraPosition(probe, state);
            ApplyManagerModes(probe, state, cameraFollowing);
        }

        if (!anyCameraFollowing)
            ReflectionRacerProxyRuntime.Clear();
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableScriptedProbeTimeSlicing)
            RestoreScriptedModes();

        int resolution = PerformanceRuntime.Options.ReflectedSkyCubemapResolution;
        if (PerformanceRuntime.Active && resolution != _lastResolution)
        {
            _lastResolution = resolution;
            SkyboxManager manager = SkyboxManager.Current;
            if (manager != null && RealtimeReflectionsEnabled())
            {
                NeedNewCubemapField.SetValue(manager, true);
                manager.SetToSkybox(manager.current, true, manager.GetCurrentCustomSkybox(), true);
            }
        }
    }

    public static void SceneUnloaded()
    {
        ReflectionRacerProxyRuntime.ResetForScene();
        RestoreCameraPositions();
        RestoreRealtimeModes();
        _cameraFollowerOperational = true;
        CleanupDeadOwners();
    }

    public static void InvalidateLocalRendererCache(SetupCar setup)
        => ReflectionRacerProxyRuntime.InvalidateLocalPlayer(setup);

    public static void InvalidateModelRendererCache(SetupModelCar setup)
        => ReflectionRacerProxyRuntime.InvalidateRendererRoot(setup);

    public static void Shutdown()
    {
        if (_beforeRenderSubscribed)
        {
            Application.onBeforeRender -= OnBeforeRender;
            _beforeRenderSubscribed = false;
        }

        ReflectionRacerProxyRuntime.Clear();
        RestoreCameraPositions();
        RestoreRealtimeModes();
        RestoreScriptedModes();
        CleanupDeadOwners();
        Managers.Clear();
        ScriptedProbes.Clear();
        OwnedCubemaps.Clear();
        ManagerCubemaps.Clear();
        ReflectionCapturePipeline.Shutdown();
    }

    public static void SetExternalSuppression(bool suppressed)
    {
        ReflectionRacerProxyRuntime.Clear();
        if (suppressed)
        {
            RestoreCameraPositions();
            RestoreRealtimeModes();
            RestoreScriptedModes();
            return;
        }

        OnOptionsChanged();
    }

    private static void OnBeforeRender()
    {
        if (ReflectionSuppressionApi.IsSuppressed)
        {
            ReflectionRacerProxyRuntime.Clear();
            return;
        }

        SkyboxManager manager = SkyboxManager.Current;
        if (manager == null)
        {
            ReflectionRacerProxyRuntime.Clear();
            return;
        }

        Managers.Add(manager);
        ReflectionProbe? probe = GetRealtimeProbe(manager);
        if (probe == null)
        {
            ReflectionRacerProxyRuntime.Clear();
            return;
        }

        ManagerState state = ManagerStates.GetOrCreateValue(manager);
        bool cameraFollowing = false;
        Camera camera = null!;
        if (_cameraFollowerOperational)
        {
            try
            {
                cameraFollowing = PrepareCameraFollowing(manager, probe, state, out camera);
            }
            catch (Exception exception)
            {
                ReflectionRacerProxyRuntime.Clear();
                RestoreCameraPosition(probe, state);
                _cameraFollowerOperational = false;
                PerformanceRuntime.Logger.LogWarning(
                    $"Camera-following racer reflections disabled until scene/options refresh: {exception}");
            }
        }
        else
        {
            ReflectionRacerProxyRuntime.Clear();
            RestoreCameraPosition(probe, state);
        }

        ApplyManagerModes(probe, state, cameraFollowing);
        TickManager(manager, probe, state, cameraFollowing ? camera : null);
    }

    private static bool PrepareCameraFollowing(
        SkyboxManager manager,
        ReflectionProbe probe,
        ManagerState state,
        out Camera camera)
    {
        if (!TryGetCameraFollowState(manager, probe, out camera))
        {
            ReflectionRacerProxyRuntime.Clear();
            RestoreCameraPosition(probe, state);
            return false;
        }

        state.CameraFollowing = true;
        ReflectionRacerProxyRuntime.ValidateExistingCaptureLayer(manager, probe, camera);
        return true;
    }

    private static void SynchronizeReflectionSubject(SkyboxManager manager, ReflectionProbe probe, Camera camera)
    {
        if (TryGetReflectionSubject(
                out UnityEngine.Object subjectIdentity,
                out Transform primaryRoot,
                out Transform? secondaryRoot))
        {
            ReflectionRacerProxyRuntime.Prepare(
                manager,
                probe,
                camera,
                subjectIdentity,
                primaryRoot,
                secondaryRoot);
        }
        else
        {
            ReflectionRacerProxyRuntime.Clear();
        }
    }

    private static void TickManager(
        SkyboxManager manager,
        ReflectionProbe probe,
        ManagerState state,
        Camera? camera)
    {
        if (camera != null)
        {
            try { TickCameraCapture(manager, probe, state, camera); }
            catch (Exception exception)
            {
                RetirePipeline(state);
                ReflectionRacerProxyRuntime.Clear();
                RestoreCameraPosition(probe, state);
                _cameraFollowerOperational = false;
                PerformanceRuntime.Logger.LogWarning($"Coherent racer reflections disabled: {exception.Message}");
                ApplyManagerModes(probe, state, false);
            }
            return;
        }
        RetirePipeline(state);
        bool canCapture = state.Throttling && probe.gameObject.activeInHierarchy &&
            !IsSplitscreen(manager) && RealtimeReflectionsEnabled();
        bool finished = !canCapture || state.RenderId < 0 || probe.IsFinishedRendering(state.RenderId);
        Vector3 position = probe.transform.position;
        double now = Time.realtimeSinceStartup;
        bool due = canCapture && state.Scheduler.ShouldRender(
                now,
                position.x,
                position.y,
                position.z,
                PerformanceRuntime.Options.RealtimeProbeUpdatesPerSecond,
                PerformanceRuntime.Options.RealtimeProbeMovementThreshold,
                state.Force,
                finished);
        if (camera != null && ReflectionCapturePolicy.ShouldSynchronizeProxies(state.Throttling, due, !finished))
        {
            try
            {
                SynchronizeReflectionSubject(manager, probe, camera);
            }
            catch (Exception exception)
            {
                ReflectionRacerProxyRuntime.Clear();
                RestoreCameraPosition(probe, state);
                _cameraFollowerOperational = false;
                PerformanceRuntime.Logger.LogWarning(
                    $"Camera-following racer reflections disabled until scene/options refresh: {exception}");
                ApplyManagerModes(probe, state, false);
                TickManager(manager, probe, state, null);
                return;
            }
        }
        if (!due) return;

        state.RenderId = probe.RenderProbe();
        state.Scheduler.MarkRendered(now, position.x, position.y, position.z);
        state.Force = false;
    }

    private static void TickCameraCapture(SkyboxManager manager, ReflectionProbe probe, ManagerState state, Camera camera)
    {
        double now = Time.realtimeSinceStartup;
        if (state.Pipeline != null && state.Pipeline.Poll(now))
        {
            LastCaptureLatencyMs = state.Pipeline.LastLatencyMs;
            CompletedCaptures++;
            ReflectionRacerProxyRuntime.SuspendCapture();
        }
        if (state.Pipeline != null && state.Pipeline.Aborted)
        {
            state.Pipeline = null; state.Force = true; ReflectionRacerProxyRuntime.SuspendCapture();
            return;
        }
        if (state.Pipeline != null && state.Pipeline.Pending)
        {
            if (ReflectionCapturePolicy.NeedsCaptureGeometry(true, state.CaptureStartedFrame, Time.frameCount, false))
                SynchronizeReflectionSubject(manager, probe, camera);
            else ReflectionRacerProxyRuntime.SuspendCapture();
            return;
        }
        if (state.Pipeline != null && !state.Pipeline.Matches(probe)) RetirePipeline(state);
        Vector3 origin = camera.transform.position;
        bool due = state.Scheduler.ShouldRender(now, origin.x, origin.y, origin.z,
            PerformanceRuntime.Options.RealtimeProbeUpdatesPerSecond,
            PerformanceRuntime.Options.RealtimeProbeMovementThreshold,
            state.Force || !PerformanceRuntime.Options.EnableRealtimeProbeThrottling, true);
        if (!due) return;
        SynchronizeReflectionSubject(manager, probe, camera);
        if (state.Pipeline == null) state.Pipeline = new ReflectionCapturePipeline(probe);
        var slicing = PerformanceRuntime.Options.EnableLowLatencyReflections && _latencyBudget.AllowsImmediateCapture(now)
            ? ReflectionProbeTimeSlicingMode.NoTimeSlicing : ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        state.Pipeline.Begin(origin, slicing, now);
        state.CaptureStartedFrame = Time.frameCount;
        state.Scheduler.MarkRendered(now, origin.x, origin.y, origin.z);
        state.Force = false;
    }

    private static void RetirePipeline(ManagerState state)
    {
        state.Pipeline?.Retire();
        state.Pipeline = null;
    }

    private static void ApplyManagerModes(
        ReflectionProbe probe,
        ManagerState state,
        bool cameraFollowing)
    {
        bool throttling = PerformanceRuntime.Active &&
            (PerformanceRuntime.Options.EnableRealtimeProbeThrottling || cameraFollowing);
        if (!throttling && !cameraFollowing)
        {
            RestoreRealtimeMode(probe, state);
            return;
        }

        if (!state.ModesCaptured)
        {
            state.ModesCaptured = true;
            state.OriginalRefresh = probe.refreshMode;
            state.OriginalTimeSlicing = probe.timeSlicingMode;
        }

        if (state.Throttling != throttling)
        {
            state.Throttling = throttling;
            state.RenderId = -1;
            state.Force = true;
            state.Scheduler.Reset();
        }

        ReflectionProbeRefreshMode desiredRefresh = throttling
            ? ReflectionProbeRefreshMode.ViaScripting
            : state.OriginalRefresh;
        ReflectionProbeTimeSlicingMode desiredTimeSlicing;
        switch (ReflectionCapturePolicy.SelectTimeSlicing(
                    cameraFollowing,
                    PerformanceRuntime.Options.EnableScriptedProbeTimeSlicing))
        {
            case ReflectionTimeSlicingPolicy.AllFacesAtOnce:
                desiredTimeSlicing = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
                break;
            case ReflectionTimeSlicingPolicy.IndividualFaces:
                desiredTimeSlicing = ReflectionProbeTimeSlicingMode.IndividualFaces;
                break;
            default:
                desiredTimeSlicing = state.OriginalTimeSlicing;
                break;
        }

        if (probe.refreshMode != desiredRefresh)
            probe.refreshMode = desiredRefresh;
        if (probe.timeSlicingMode != desiredTimeSlicing)
            probe.timeSlicingMode = desiredTimeSlicing;
    }

    private static bool TryGetCameraFollowState(
        SkyboxManager manager,
        ReflectionProbe probe,
        out Camera camera)
    {
        bool cameraAvailable = TryGetActivePlayerCamera(out camera);
        bool splitScreen = IsSplitscreen(manager);
        return _cameraFollowerOperational && ReflectionCapturePolicy.ShouldFollowCamera(
            PerformanceRuntime.Active,
            PerformanceRuntime.Options.EnableCameraOriginRacerReflections,
            RealtimeReflectionsEnabled(),
            splitScreen,
            probe.gameObject.activeInHierarchy,
            cameraAvailable);
    }

    private static bool TryGetReflectionSubject(
        out UnityEngine.Object subjectIdentity,
        out Transform primaryRoot,
        out Transform? secondaryRoot)
    {
        subjectIdentity = null!;
        primaryRoot = null!;
        secondaryRoot = null;

        PlayerManager playerManager = PlayerManager.Instance;
        GameMaster? master = playerManager == null ? null : playerManager.currentMaster;
        SetupCar? localPlayer = GetLocalPlayer();
        NetworkedZeepkistGhost? spectatedGhost = null;
        if (master != null && master.isPhotoMode && master.flyingCamera != null)
        {
            SpectatorZeepkistTarget target = master.flyingCamera.GetSpectatorTarget();
            if (target != null)
                spectatedGhost = target.ghost;
        }

        ReflectionCaptureSubjectKind kind = ReflectionCapturePolicy.SelectSubject(
            master != null && master.isPhotoMode,
            spectatedGhost != null,
            localPlayer != null);
        if (kind == ReflectionCaptureSubjectKind.LocalPlayer && localPlayer != null)
        {
            subjectIdentity = localPlayer;
            primaryRoot = localPlayer.transform;
            return true;
        }

        if (kind != ReflectionCaptureSubjectKind.SpectatedGhost || spectatedGhost == null)
            return false;

        Transform? ghostModel = spectatedGhost.ghostModel == null
            ? null
            : spectatedGhost.ghostModel.transform;
        Transform? cameraManModel = spectatedGhost.cameraManModel == null
            ? null
            : spectatedGhost.cameraManModel.transform;
        if (ghostModel == null && cameraManModel == null)
            return false;

        subjectIdentity = spectatedGhost;
        primaryRoot = ghostModel ?? cameraManModel!;
        secondaryRoot = ghostModel != null && cameraManModel != null
            ? cameraManModel
            : null;
        return true;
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

    private static bool RealtimeReflectionsEnabled()
    {
        PlayerManager playerManager = PlayerManager.Instance;
        return playerManager != null &&
               playerManager.instellingen != null &&
               playerManager.instellingen.Settings.v16_realtime_reflections;
    }

    private static void RestoreCameraPositions()
    {
        foreach (SkyboxManager manager in Managers)
        {
            // Unity can destroy the scene object before the sceneUnloaded callback.
            // The managed key still owns the capture buffers even if the probe is gone.
            if (!ManagerStates.TryGetValue(manager, out ManagerState state))
                continue;
            ReflectionProbe? probe = manager == null ? null : GetRealtimeProbe(manager);
            if (probe != null)
                RestoreCameraPosition(probe, state);
            else
                RetirePipeline(state);
        }
    }

    private static void RestoreCameraPosition(ReflectionProbe probe, ManagerState state)
    {
        RetirePipeline(state);
        if (!state.CameraFollowing)
            return;
        if (state.HasVanillaPosition && probe.transform.position != state.VanillaPosition)
            probe.transform.position = state.VanillaPosition;
        state.CameraFollowing = false;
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
            ReflectionProbe? probe = GetRealtimeProbe(manager);
            if (probe != null)
                RestoreRealtimeMode(probe, state);
        }
    }

    private static void RestoreRealtimeMode(ReflectionProbe probe, ManagerState state)
    {
        RetirePipeline(state);
        if (!state.ModesCaptured)
            return;
        if (probe.refreshMode != state.OriginalRefresh)
            probe.refreshMode = state.OriginalRefresh;
        if (probe.timeSlicingMode != state.OriginalTimeSlicing)
            probe.timeSlicingMode = state.OriginalTimeSlicing;
        state.ModesCaptured = false;
        state.Throttling = false;
        state.RenderId = -1;
        state.Scheduler.Reset();
    }

    private static void RestoreScriptedModes()
    {
        foreach (ReflectionProbe probe in ScriptedProbes)
        {
            if (probe != null &&
                ScriptedStates.TryGetValue(probe, out ScriptedProbeState state) &&
                state.TimeSlicingChanged)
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

    private static ReflectionProbe? GetRealtimeProbe(SkyboxManager manager)
        => RealtimeProbeField.GetValue(manager) as ReflectionProbe;

    private static FieldInfo RequireField(Type type, string name)
        => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ??
           throw new MissingFieldException(type.FullName, name);
}

internal static class ReflectionPatches
{
    public static void LocalCarSetupPostfix(SetupCar __instance)
        => ReflectionRuntime.InvalidateLocalRendererCache(__instance);

    public static void ModelCarSetupPostfix(SetupModelCar __instance)
        => ReflectionRuntime.InvalidateModelRendererCache(__instance);

    public static bool SetRealtimePositionPrefix(SkyboxManager __instance, ref Vector3 position)
        => ReflectionRuntime.BeforeSetRealtimePosition(__instance, ref position);

    public static void SetToSkyboxPostfix(SkyboxManager __instance)
        => ReflectionRuntime.ObserveSkybox(__instance);

    public static IEnumerable<CodeInstruction> SetToSkyboxTranspiler(IEnumerable<CodeInstruction> source)
    {
        var instructions = new List<CodeInstruction>(source);
        ConstructorInfo cubemapConstructor = AccessTools.Constructor(
            typeof(Cubemap),
            new[] { typeof(int), typeof(TextureFormat), typeof(int) });
        MethodInfo cubemapFactory = AccessTools.Method(
            typeof(ReflectionRuntime),
            nameof(ReflectionRuntime.CreateOwnedCubemap));
        MethodInfo renderProbe = AccessTools.Method(
            typeof(ReflectionProbe),
            nameof(ReflectionProbe.RenderProbe),
            Type.EmptyTypes);
        MethodInfo guardedRender = AccessTools.Method(
            typeof(ReflectionRuntime),
            nameof(ReflectionRuntime.RenderScriptedProbe));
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

        if (cubemapCount != PatchContracts.SkyCubemaps || renderCount != PatchContracts.SkyProbeRenders)
        {
            throw new InvalidOperationException(
                $"SkyboxManager.SetToSkybox pattern mismatch: cubemaps={cubemapCount}, renders={renderCount}.");
        }
        return instructions;
    }
}
