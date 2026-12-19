using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class LightingRuntime
{
    private sealed class LightLodState
    {
        public Light Light = null!;
        public HxVolumetricLight? Volumetric;
        public bool OriginalLightEnabled;
        public LightShadows OriginalLightShadows;
        public bool OriginalVolumetricEnabled;
        public bool OriginalVolumetricShadows;
        public bool OriginalVolumetricShadowCasting;
        public bool LogicEnabled = true;
        public bool CustomBudgetActive;
        public bool DirectBudgetAllowed = true;
        public bool VolumetricBudgetAllowed = true;
        public bool ShadowBudgetAllowed = true;
        public int Phase;
        public bool SyncDirty = true;
        public LightSyncSnapshot Synced;
    }

    private readonly struct LightSyncSnapshot
    {
        private readonly int _flags;
        private readonly LightShadows _shadows;
        private readonly float _distance, _shadowDistance, _previousDistance;

        public LightSyncSnapshot(LightLOD lod, BaseGameSettingsScriptableObject settings,
            bool categoryEnabled, bool onlineAllowed, float distance, float shadowDistance,
            LightShadows shadows, bool volumetrics, bool volumetricShadows, bool checksDistance,
            float previousDistance)
        {
            _flags = (categoryEnabled ? 1 : 0) | (onlineAllowed ? 2 : 0) |
                (volumetrics ? 4 : 0) | (volumetricShadows ? 8 : 0) | (checksDistance ? 16 : 0) |
                (settings.graphics_volumetric_light ? 32 : 0) | (settings.shadows_volumetric ? 64 : 0) |
                (GlobalShadowsEnabled(settings) ? 128 : 0) | (lod.overrideDisableVolumetric ? 256 : 0) |
                (lod.thisLightType == LightLOD.LightLODEnumThing.Directional ? 512 : 0);
            _shadows = shadows;
            _distance = distance; _shadowDistance = shadowDistance; _previousDistance = previousDistance;
        }

        public bool Matches(LightSyncSnapshot other)
            => _flags == other._flags && _shadows == other._shadows &&
               _distance.Equals(other._distance) && _shadowDistance.Equals(other._shadowDistance) &&
               _previousDistance.Equals(other._previousDistance);
    }

    private sealed class CameraState
    {
        public HxVolumetricCamera Camera = null!;
        public bool OriginalEnabled;
    }

    private sealed class LampState
    {
        public bool OriginalEnabled;
        public bool DisabledByPlugin;
    }

    private sealed class DirectionalState
    {
        public Light Sun = null!;
        public HxVolumetricLight? Volumetric;
        public LightShadows OriginalSunShadows;
        public bool OriginalVolumetricEnabled;
        public bool OriginalVolumetricShadows;
        public bool OriginalVolumetricShadowCasting;
    }

    private static readonly ConditionalWeakTable<LightLOD, LightLodState> LightStates =
        new ConditionalWeakTable<LightLOD, LightLodState>();
    private static readonly ConditionalWeakTable<Light, LightLodState> LightStatesByLight =
        new ConditionalWeakTable<Light, LightLodState>();
    private static readonly ConditionalWeakTable<HXVolumetricListenToSettings, CameraState> CameraStates =
        new ConditionalWeakTable<HXVolumetricListenToSettings, CameraState>();
    private static readonly ConditionalWeakTable<LampBrightness, LampState> LampStates =
        new ConditionalWeakTable<LampBrightness, LampState>();
    private static readonly ConditionalWeakTable<SkyboxManager, DirectionalState> DirectionalStates =
        new ConditionalWeakTable<SkyboxManager, DirectionalState>();
    private static readonly HashSet<LightLOD> Lights = new HashSet<LightLOD>();
    private static readonly HashSet<HXVolumetricListenToSettings> Cameras = new HashSet<HXVolumetricListenToSettings>();
    private static readonly HashSet<LampBrightness> Lamps = new HashSet<LampBrightness>();
    private static readonly HashSet<SkyboxManager> DirectionalManagers = new HashSet<SkyboxManager>();

    private static AccessTools.FieldRef<LightLOD, bool> DoThisLight = null!;
    private static AccessTools.FieldRef<LightLOD, bool> CheckDistance = null!;
    private static AccessTools.FieldRef<LightLOD, float> TurnOffDistance = null!;
    private static AccessTools.FieldRef<LightLOD, float> PreviousDistance = null!;
    private static AccessTools.FieldRef<LightLOD, bool> OverrideUpdate = null!;

    internal static void PrepareLights()
    {
        DoThisLight = AccessTools.FieldRefAccess<LightLOD, bool>("doThisLight");
        CheckDistance = AccessTools.FieldRefAccess<LightLOD, bool>("checkForDistance");
        TurnOffDistance = AccessTools.FieldRefAccess<LightLOD, float>("turnOffDistance");
        PreviousDistance = AccessTools.FieldRefAccess<LightLOD, float>("previousDistance");
        OverrideUpdate = AccessTools.FieldRefAccess<LightLOD, bool>("overrideUpdateThisRound");
    }

    private static int _nextLightPhase;

    public static bool SetLightLodState(LightLOD lod)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableVolumetricStateSync)
            return true;
        if (PlayerManager.Instance == null)
            return false;

        LightLodState state = GetLightState(lod);
        state.SyncDirty = true;
        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        GetCategorySettings(
            lod,
            settings,
            out bool categoryEnabled,
            out bool onlineAllowed,
            out float distance,
            out float shadowDistance,
            out LightShadows shadows,
            out bool categoryVolumetrics,
            out bool categoryVolumetricShadows,
            out bool checksDistance);

        bool allowed = categoryEnabled && onlineAllowed && state.LogicEnabled;
        DoThisLight(lod) = allowed;
        CheckDistance(lod) = checksDistance;
        TurnOffDistance(lod) = distance;

        float previousDistance = PreviousDistance(lod);
        LightShadows effectiveShadows = GlobalShadowsEnabled(settings) &&
                                        (!checksDistance || previousDistance < shadowDistance)
            ? shadows
            : LightShadows.None;
        bool withinDistance = !checksDistance ||
                              previousDistance < distance;
        EffectiveLightState effective = EvaluateEffectiveState(
            lod,
            state,
            settings,
            categoryEnabled,
            onlineAllowed,
            withinDistance,
            categoryVolumetrics,
            categoryVolumetricShadows,
            effectiveShadows != LightShadows.None);

        if (lod.thisLightType != LightLOD.LightLODEnumThing.Directional)
            SetLightEnabled(state.Light, effective.UnityEnabled);
        SetLightShadows(
            state.Light,
            effective.UnityShadows ? effectiveShadows : LightShadows.None);
        SyncVolumetric(state, settings, lod, categoryVolumetrics, effective);
        return false;
    }

    public static void AfterLightLodUpdate(LightLOD lod, bool originalRan = true)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableVolumetricStateSync || PlayerManager.Instance == null)
            return;
        LightLodState state = GetLightState(lod);
        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        GetCategorySettings(
            lod,
            settings,
            out bool categoryEnabled,
            out bool onlineAllowed,
            out float distance,
            out float shadowDistance,
            out LightShadows shadows,
            out bool volumetrics,
            out bool volumetricShadows,
            out bool checksDistance);
        float previousDistance = PreviousDistance(lod);
        var snapshot = new LightSyncSnapshot(lod, settings, categoryEnabled, onlineAllowed,
            distance, shadowDistance, shadows, volumetrics, volumetricShadows, checksDistance, previousDistance);
        // Read managed settings even on skipped phases, so live edits still invalidate immediately.
        if (!originalRan && !state.SyncDirty && state.Synced.Matches(snapshot)) return;
        LightShadows effectiveShadows = GlobalShadowsEnabled(settings) &&
                                        (!checksDistance || previousDistance < shadowDistance)
            ? shadows
            : LightShadows.None;
        EffectiveLightState effective = EvaluateEffectiveState(
            lod,
            state,
            settings,
            categoryEnabled,
            onlineAllowed,
            !checksDistance || previousDistance < distance,
            volumetrics,
            volumetricShadows,
            effectiveShadows != LightShadows.None);
        if (lod.thisLightType != LightLOD.LightLODEnumThing.Directional)
            SetLightEnabled(state.Light, effective.UnityEnabled);
        SetLightShadows(
            state.Light,
            effective.UnityShadows ? effectiveShadows : LightShadows.None);
        SyncVolumetric(state, settings, lod, volumetrics, effective);
        state.Synced = snapshot;
        state.SyncDirty = false;
    }

    public static bool BeforeLightLodUpdate(LightLOD lod)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableLightLodScheduler)
            return true;
        LightLodState state = GetLightState(lod);
        bool forced = OverrideUpdate(lod);
        float previousDistance = PreviousDistance(lod);
        float turnOffDistance = TurnOffDistance(lod);
        if (forced || previousDistance < turnOffDistance)
            return true;
        if (!FrameSchedulers.ShouldRunPhase(Time.frameCount, state.Phase, PerformanceRuntime.Options.LightLodIntervalFrames, false))
            return false;
        OverrideUpdate(lod) = true;
        return true;
    }

    public static float GetFarLightRandomValue()
        => PerformanceRuntime.Active && PerformanceRuntime.Options.EnableLightLodScheduler
            ? 0f
            : UnityEngine.Random.value;

    public static void SetLogicEnabled(LightLOD lod, bool enabled)
    {
        LightLodState state = GetLightState(lod);
        state.SyncDirty |= state.LogicEnabled != enabled;
        state.LogicEnabled = enabled;
    }

    public static void SetCustomBudgetState(
        LightLOD lod,
        bool active,
        bool directAllowed,
        bool volumetricAllowed,
        bool shadowAllowed)
    {
        LightLodState state = GetLightState(lod);
        state.SyncDirty |= state.CustomBudgetActive != active || state.DirectBudgetAllowed != directAllowed ||
            state.VolumetricBudgetAllowed != volumetricAllowed || state.ShadowBudgetAllowed != shadowAllowed;
        state.CustomBudgetActive = active;
        state.DirectBudgetAllowed = directAllowed;
        state.VolumetricBudgetAllowed = volumetricAllowed;
        state.ShadowBudgetAllowed = shadowAllowed;
    }

    public static float GetPreviousDistance(LightLOD lod)
        => PreviousDistance(lod);

    public static bool UpdateHxCamera(HXVolumetricListenToSettings listener)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableVolumetricStateSync)
            return true;
        if (listener.volumeScript == null || PlayerManager.Instance == null)
            return false;

        CameraState state = CameraStates.GetOrCreateValue(listener);
        if (state.Camera == null)
        {
            state.Camera = listener.volumeScript;
            state.OriginalEnabled = listener.volumeScript.enabled;
            Cameras.Add(listener);
        }

        bool simulateLofi = SkyboxManager.Current != null && SkyboxManager.Current.simulateLofi;
        SetBehaviourEnabled(listener.volumeScript, PlayerManager.Instance.instellingen.Settings.graphics_volumetric_light && !simulateLofi);
        return false;
    }

    public static void UpdateLampWatcher(LampBrightness lamp)
    {
        LampState state = LampStates.GetOrCreateValue(lamp);
        if (!Lamps.Contains(lamp))
        {
            state.OriginalEnabled = lamp.enabled;
            Lamps.Add(lamp);
        }

        bool shouldDisable = PerformanceRuntime.Active &&
                             PerformanceRuntime.Options.EnableIdleLampWatcherSuspension &&
                             !lamp.useScaling;
        if (shouldDisable && lamp.enabled)
        {
            lamp.enabled = false;
            state.DisabledByPlugin = true;
        }
        else if (!shouldDisable && state.DisabledByPlugin)
        {
            lamp.enabled = true;
            state.DisabledByPlugin = false;
        }
    }

    public static void Tick()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableVolumetricStateSync)
            return;
        SyncDirectionalSun();
    }

    public static void OnOptionsChanged()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableVolumetricStateSync)
            RestoreLightAndCameraState();
        else
        {
            foreach (LightLOD light in Lights)
            {
                if (light != null)
                    _ = SetLightLodState(light);
            }
            foreach (HXVolumetricListenToSettings camera in Cameras)
            {
                if (camera != null)
                    _ = UpdateHxCamera(camera);
            }
            SyncDirectionalSun();
        }
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableIdleLampWatcherSuspension)
            RestoreLampState();
        else
        {
            foreach (LampBrightness lamp in Lamps)
            {
                if (lamp != null)
                    UpdateLampWatcher(lamp);
            }
        }
    }

    public static void PruneDestroyed()
    {
        Lights.RemoveWhere(value => value == null);
        Cameras.RemoveWhere(value => value == null);
        Lamps.RemoveWhere(value => value == null);
        DirectionalManagers.RemoveWhere(value => value == null);
    }

    public static void Shutdown()
    {
        RestoreLightAndCameraState();
        RestoreLampState();
    }

    public static void SetLightEnabled(Light light, bool enabled)
    {
        if (light != null && LightStatesByLight.TryGetValue(light, out LightLodState state) &&
            state.CustomBudgetActive)
            enabled &= state.DirectBudgetAllowed;
        if (light != null && light.enabled != enabled)
            light.enabled = enabled;
    }

    public static void SetLightShadows(Light light, LightShadows shadows)
    {
        if (light != null && LightStatesByLight.TryGetValue(light, out LightLodState state) &&
            state.CustomBudgetActive &&
            (!state.DirectBudgetAllowed || !state.ShadowBudgetAllowed))
            shadows = LightShadows.None;
        if (light != null && light.shadows != shadows)
            light.shadows = shadows;
    }

    private static LightLodState GetLightState(LightLOD lod)
    {
        LightLodState state = LightStates.GetOrCreateValue(lod);
        if (state.Light != null)
            return state;

        state.Light = lod.GetComponent<Light>();
        state.Volumetric = lod.GetComponent<HxVolumetricLight>();
        state.OriginalLightEnabled = state.Light != null && state.Light.enabled;
        state.OriginalLightShadows = state.Light != null ? state.Light.shadows : LightShadows.None;
        if (state.Light != null && !LightStatesByLight.TryGetValue(state.Light, out _))
            LightStatesByLight.Add(state.Light, state);
        if (state.Volumetric != null)
        {
            state.OriginalVolumetricEnabled = state.Volumetric.enabled;
            state.OriginalVolumetricShadows = state.Volumetric.Shadows;
            state.OriginalVolumetricShadowCasting = state.Volumetric.ShadowCasting;
        }
        state.Phase = _nextLightPhase++;
        Lights.Add(lod);
        return state;
    }

    private static void SyncVolumetric(
        LightLodState state,
        BaseGameSettingsScriptableObject settings,
        LightLOD lod,
        bool categoryVolumetrics,
        EffectiveLightState effective)
    {
        HxVolumetricLight? volumetric = state.Volumetric;
        if (volumetric == null)
            return;

        bool enabled = effective.VolumetricEnabled;
        bool shadows = effective.VolumetricShadows;
        if (!PerformanceRuntime.Options.EnableInactiveVolumetricLightSuspension &&
            !state.CustomBudgetActive)
        {
            enabled = settings.graphics_volumetric_light &&
                      categoryVolumetrics &&
                      !lod.overrideDisableVolumetric;
            shadows = enabled &&
                      GlobalShadowsEnabled(settings) &&
                      settings.shadows_volumetric &&
                      effective.VolumetricShadows;
        }
        SetBehaviourEnabled(volumetric, enabled);
        if (volumetric.Shadows != shadows)
            volumetric.Shadows = shadows;
        if (volumetric.ShadowCasting != shadows)
            volumetric.ShadowCasting = shadows;
    }

    private static EffectiveLightState EvaluateEffectiveState(
        LightLOD lod,
        LightLodState state,
        BaseGameSettingsScriptableObject settings,
        bool categoryEnabled,
        bool onlineAllowed,
        bool withinDistance,
        bool categoryVolumetrics,
        bool categoryVolumetricShadows,
        bool unityShadows)
        => LightStateEvaluator.Evaluate(new LightStateInputs(
            categoryEnabled,
            onlineAllowed,
            withinDistance,
            state.LogicEnabled,
            settings.graphics_volumetric_light,
            categoryVolumetrics,
            !lod.overrideDisableVolumetric,
            GlobalShadowsEnabled(settings),
            settings.shadows_volumetric,
            categoryVolumetricShadows,
            unityShadows,
            !state.CustomBudgetActive || state.DirectBudgetAllowed,
            !state.CustomBudgetActive || state.VolumetricBudgetAllowed,
            !state.CustomBudgetActive || state.ShadowBudgetAllowed));

    private static void SyncDirectionalSun()
    {
        SkyboxManager skybox = SkyboxManager.Current;
        if (skybox == null || PlayerManager.Instance == null || skybox.sun == null)
            return;

        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        DirectionalState state = DirectionalStates.GetOrCreateValue(skybox);
        if (state.Sun == null)
        {
            state.Sun = skybox.sun;
            state.Volumetric = skybox.volumeLight;
            state.OriginalSunShadows = skybox.sun.shadows;
            if (skybox.volumeLight != null)
            {
                state.OriginalVolumetricEnabled = skybox.volumeLight.enabled;
                state.OriginalVolumetricShadows = skybox.volumeLight.Shadows;
                state.OriginalVolumetricShadowCasting = skybox.volumeLight.ShadowCasting;
            }
            DirectionalManagers.Add(skybox);
        }
        SetLightShadows(
            skybox.sun,
            GlobalShadowsEnabled(settings) ? settings.lights_shadow_directional : LightShadows.None);
        if (skybox.volumeLight == null)
            return;

        bool enabled = skybox.sun.enabled &&
                       settings.graphics_volumetric_light &&
                       settings.lights_volumetric_direction &&
                       !skybox.simulateLofi;
        bool shadows = enabled &&
                       GlobalShadowsEnabled(settings) &&
                       settings.shadows_volumetric &&
                       settings.lights_shadow_volumetric_direction &&
                       skybox.sun.shadows != LightShadows.None;
        SetBehaviourEnabled(skybox.volumeLight, enabled);
        if (skybox.volumeLight.Shadows != shadows)
            skybox.volumeLight.Shadows = shadows;
        if (skybox.volumeLight.ShadowCasting != shadows)
            skybox.volumeLight.ShadowCasting = shadows;
    }

    private static void GetCategorySettings(
        LightLOD lod,
        BaseGameSettingsScriptableObject settings,
        out bool enabled,
        out bool onlineAllowed,
        out float distance,
        out float shadowDistance,
        out LightShadows shadows,
        out bool volumetrics,
        out bool volumetricShadows,
        out bool checksDistance)
    {
        onlineAllowed = true;
        checksDistance = lod.thisLightType != LightLOD.LightLODEnumThing.Directional;
        switch (lod.thisLightType)
        {
            case LightLOD.LightLODEnumThing.Directional:
                enabled = true;
                distance = float.PositiveInfinity;
                shadowDistance = float.PositiveInfinity;
                shadows = settings.lights_shadow_directional;
                volumetrics = settings.lights_volumetric_direction;
                volumetricShadows = settings.lights_shadow_volumetric_direction;
                break;
            case LightLOD.LightLODEnumThing.Streetlamp:
                enabled = settings.lights_toggle_streetlamps;
                distance = settings.lights_distance_streetlamps;
                shadowDistance = settings.lights_shadow_cast_streetlamps_off;
                shadows = settings.lights_shadow_streetlamps;
                volumetrics = settings.lights_volumetric_streetlamps;
                volumetricShadows = settings.lights_shadow_volumetric_streetlamps;
                break;
            case LightLOD.LightLODEnumThing.Zeepkist:
                enabled = settings.lights_toggle_zeepkists;
                onlineAllowed = !lod.isOnlinePlayer || !PlayerManager.Instance.instellingen.Settings.online_disable_zeepkist_lights;
                distance = settings.lights_distance_zeepkists;
                shadowDistance = settings.lights_shadow_cast_zeepkists_off;
                shadows = settings.lights_shadow_zeepkists;
                volumetrics = settings.lights_volumetric_zeepkist;
                volumetricShadows = settings.lights_shadow_volumetric_zeepkists;
                break;
            case LightLOD.LightLODEnumThing.StaticDetail:
                enabled = settings.lights_toggle_details_static;
                distance = settings.lights_distance_details_static;
                shadowDistance = settings.lights_shadow_cast_details_static_off;
                shadows = settings.lights_shadow_details_static;
                volumetrics = settings.lights_volumetric_details_static;
                volumetricShadows = settings.lights_shadow_volumetric_details_static;
                break;
            default:
                enabled = settings.lights_toggle_details_dynamic;
                distance = settings.lights_distance_details_dynamic;
                shadowDistance = settings.lights_shadow_cast_details_dynamic_off;
                shadows = settings.lights_shadow_details_dynamic;
                volumetrics = settings.lights_volumetric_details_dynamic;
                volumetricShadows = settings.lights_shadow_volumetric_details_dynamic;
                break;
        }
    }

    private static bool GlobalShadowsEnabled(BaseGameSettingsScriptableObject settings)
        => (int)settings.shadow_quality != 0;

    private static void SetBehaviourEnabled(Behaviour behaviour, bool enabled)
    {
        if (behaviour != null && behaviour.enabled != enabled)
            behaviour.enabled = enabled;
    }

    private static void RestoreLightAndCameraState()
    {
        foreach (LightLOD lod in Lights)
        {
            if (lod == null || !LightStates.TryGetValue(lod, out LightLodState state))
                continue;
            SetLightEnabled(state.Light, state.OriginalLightEnabled);
            SetLightShadows(state.Light, state.OriginalLightShadows);
            if (state.Volumetric != null)
            {
                SetBehaviourEnabled(state.Volumetric, state.OriginalVolumetricEnabled);
                state.Volumetric.Shadows = state.OriginalVolumetricShadows;
                state.Volumetric.ShadowCasting = state.OriginalVolumetricShadowCasting;
            }
        }
        foreach (HXVolumetricListenToSettings listener in Cameras)
        {
            if (listener != null && CameraStates.TryGetValue(listener, out CameraState state) && state.Camera != null)
                SetBehaviourEnabled(state.Camera, state.OriginalEnabled);
        }
        foreach (SkyboxManager manager in DirectionalManagers)
        {
            if (manager == null || !DirectionalStates.TryGetValue(manager, out DirectionalState state))
                continue;
            SetLightShadows(state.Sun, state.OriginalSunShadows);
            if (state.Volumetric != null)
            {
                SetBehaviourEnabled(state.Volumetric, state.OriginalVolumetricEnabled);
                state.Volumetric.Shadows = state.OriginalVolumetricShadows;
                state.Volumetric.ShadowCasting = state.OriginalVolumetricShadowCasting;
            }
        }
    }

    private static void RestoreLampState()
    {
        foreach (LampBrightness lamp in Lamps)
        {
            if (lamp != null && LampStates.TryGetValue(lamp, out LampState state) && state.DisabledByPlugin)
            {
                lamp.enabled = state.OriginalEnabled;
                state.DisabledByPlugin = false;
            }
        }
    }

}

internal static class LogicLightRuntime
{
    private sealed class State
    {
        public bool Valid;
        public LogicLightSnapshot Snapshot;
    }

    private static readonly ConditionalWeakTable<LogicScript_DynamicLight, State> States =
        new ConditionalWeakTable<LogicScript_DynamicLight, State>();

    public static bool Update(LogicScript_DynamicLight light, List<long> inputs)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableLogicLightChangeDetection)
            return true;
        if (PlayerManager.Instance == null || PlayerManager.Instance.currentMaster == null)
            return false;
        if (inputs == null || inputs.Count < 6)
            return true;

        long range = inputs[4] != 0L ? inputs[4] : light.overrideInputRange;
        long angle = inputs[5] != 0L ? inputs[5] : light.overrideInputAngle;
        long intensity = inputs[0] != 0L ? inputs[0] : light.overrideInputIntensity;
        State state = States.GetOrCreateValue(light);
        bool active = intensity > 0L;
        LightingRuntime.SetLogicEnabled(light.lightLOD, active);
        if (PerformanceRuntime.Options.EnableVolumetricStateSync)
            _ = LightingRuntime.SetLightLodState(light.lightLOD);
        else
            LightingRuntime.SetLightEnabled(light.theLight, active);
        if (!active)
        {
            state.Valid = false;
            LightingRuntime.AfterLightLodUpdate(light.lightLOD);
            return false;
        }

        angle = Math.Max(100L, Math.Min(17900L, angle));
        var snapshot = new LogicLightSnapshot(
            range,
            angle,
            inputs[1],
            inputs[2],
            inputs[3],
            intensity,
            light.isSpotlight,
            light.disableVolumetric);
        LogicLightChange changes = state.Valid ? snapshot.CompareTo(state.Snapshot) : LogicLightChange.All;

        if ((changes & LogicLightChange.Range) != 0)
            light.brightnessScript.SetNewRange(range / 100f);
        if ((changes & LogicLightChange.Angle) != 0)
            light.brightnessScript.SetNewAngle(angle / 100f);
        if ((changes & (LogicLightChange.Color | LogicLightChange.Intensity)) != 0)
        {
            light.brightnessScript.GiveV18LightValues(
                new Color(inputs[1] / 255f, inputs[2] / 255f, inputs[3] / 255f),
                intensity / 100f);
        }
        if ((changes & (LogicLightChange.Range | LogicLightChange.Angle | LogicLightChange.Color | LogicLightChange.Intensity)) != 0)
            light.brightnessScript.SkyboxChanged();
        if ((changes & LogicLightChange.Type) != 0)
            light.theLight.type = light.isSpotlight ? LightType.Spot : LightType.Point;
        if ((changes & LogicLightChange.Volumetric) != 0 || !state.Valid)
        {
            light.lightLOD.overrideDisableVolumetric = light.disableVolumetric;
            light.lightLOD.SetVolumetricsEnabledDisabled();
        }

        state.Snapshot = snapshot;
        state.Valid = true;
        LightingRuntime.AfterLightLodUpdate(light.lightLOD);
        return false;
    }

    public static void Invalidate(LogicScript_DynamicLight light)
    {
        if (States.TryGetValue(light, out State state))
            state.Valid = false;
    }
}

internal static class LightingPatches
{
    public static void CustomLightAwakePostfix(BlockEdit_CustomLight __instance)
        => CustomLightBudgetRuntime.Register(__instance);
    public static bool SetVolumetricsPrefix(LightLOD __instance)
    { CustomLightBudgetRuntime.Notify(__instance); return LightingRuntime.SetLightLodState(__instance); }
    public static void CustomLightChangedPostfix(BlockEdit_CustomLight __instance)
        => CustomLightBudgetRuntime.Notify(__instance.lightLOD);
    public static bool LightUpdatePrefix(LightLOD __instance, out bool __state)
    {
        __state = LightingRuntime.BeforeLightLodUpdate(__instance);
        return __state;
    }
    public static void LightUpdatePostfix(LightLOD __instance, bool __state)
    {
        LightingRuntime.AfterLightLodUpdate(__instance, __state);
        if (__state) CustomLightBudgetRuntime.Notify(__instance, false);
    }
    public static bool HxListenerUpdatePrefix(HXVolumetricListenToSettings __instance) => LightingRuntime.UpdateHxCamera(__instance);
    public static void HxListenerStartPostfix(HXVolumetricListenToSettings __instance)
        => _ = LightingRuntime.UpdateHxCamera(__instance);
    public static void LampAwakePostfix(LampBrightness __instance) => LightingRuntime.UpdateLampWatcher(__instance);
    public static void LampSkyboxPostfix(LampBrightness __instance) => LightingRuntime.UpdateLampWatcher(__instance);
    public static bool LogicLightPrefix(LogicScript_DynamicLight __instance, List<long> ___newInputState)
        => LogicLightRuntime.Update(__instance, ___newInputState);
    public static void LogicInvalidatePostfix(LogicScript_DynamicLight __instance) => LogicLightRuntime.Invalidate(__instance);

    public static IEnumerable<CodeInstruction> LightUpdateTranspiler(IEnumerable<CodeInstruction> source)
    {
        var instructions = new List<CodeInstruction>(source);
        MethodInfo enabledSetter = AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled));
        MethodInfo shadowSetter = AccessTools.PropertySetter(typeof(Light), nameof(Light.shadows));
        MethodInfo randomGetter = AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value));
        MethodInfo guardedEnabled = AccessTools.Method(typeof(LightingRuntime), nameof(LightingRuntime.SetLightEnabled));
        MethodInfo guardedShadows = AccessTools.Method(typeof(LightingRuntime), nameof(LightingRuntime.SetLightShadows));
        MethodInfo scheduledRandom = AccessTools.Method(typeof(LightingRuntime), nameof(LightingRuntime.GetFarLightRandomValue));
        int enabledCount = 0;
        int shadowCount = 0;
        int randomCount = 0;

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(enabledSetter))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = guardedEnabled;
                enabledCount++;
            }
            else if (instruction.Calls(shadowSetter))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = guardedShadows;
                shadowCount++;
            }
            else if (instruction.Calls(randomGetter))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = scheduledRandom;
                randomCount++;
            }
        }

        if (enabledCount != PatchContracts.LightEnabledWrites ||
            shadowCount != PatchContracts.LightShadowWrites || randomCount != PatchContracts.LightRandomReads)
            throw new InvalidOperationException($"LightLOD.Update pattern mismatch: enabled={enabledCount}, shadows={shadowCount}, random={randomCount}.");
        return instructions;
    }
}
