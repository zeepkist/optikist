using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class CustomLightBudgetRuntime
{
    private const int EvaluationIntervalFrames = 2;
    private const int PointShadowFaceCost = 6;
    private const int SpotShadowFaceCost = 1;

    private sealed class CustomLightState
    {
        public int Id;
        public BlockEdit_CustomLight CustomLight = null!;
        public LightLOD Lod = null!;
        public Light Light = null!;
        public HxVolumetricLight? Volumetric;
        public bool DirectSelected;
        public bool VolumetricSelected;
        public bool ShadowSelected;
        public bool IndexedStatic;
        public NumericBounds CachedBounds;
    }

    private readonly struct BaseState
    {
        public BaseState(EffectiveLightState effective, LightShadows requestedShadows)
        {
            Effective = effective;
            RequestedShadows = requestedShadows;
        }

        public EffectiveLightState Effective { get; }
        public LightShadows RequestedShadows { get; }
    }

    private static readonly List<CustomLightState> Lights = new List<CustomLightState>();
    private static readonly Dictionary<int, CustomLightState> LightsById = new Dictionary<int, CustomLightState>();
    private static readonly Dictionary<LightLOD, CustomLightState> LightsByLod = new Dictionary<LightLOD, CustomLightState>();
    private static readonly List<CustomLightState> DynamicLights = new List<CustomLightState>();
    private static readonly List<CustomLightState> SelectionLights = new List<CustomLightState>();
    private static readonly List<LightSpatialEntry> SpatialEntries = new List<LightSpatialEntry>();
    private static readonly LightSpatialIndex SpatialIndex = new LightSpatialIndex();
    private static readonly HashSet<int> VisibleIds = new HashSet<int>();
    private static readonly HashSet<int> EnforceIds = new HashSet<int>();
    private static readonly HashSet<int> SelectionTouched = new HashSet<int>();
    private static bool _structureDirty = true;
    private static int _auditCursor, _lastAuditFrame = -1;
    private static readonly List<CustomLightBudgetCandidate> Candidates = new List<CustomLightBudgetCandidate>();
    private static readonly CustomLightBudgetWorkspace SelectorWorkspace = new CustomLightBudgetWorkspace();
    private static readonly HashSet<int> DirectSelection = new HashSet<int>();
    private static readonly HashSet<int> VolumetricSelection = new HashSet<int>();
    private static readonly HashSet<int> ShadowSelection = new HashSet<int>();
    private static readonly Camera?[] Cameras = new Camera?[4];
    private static readonly Plane[][] FrustumPlanes =
    {
        new Plane[6],
        new Plane[6],
        new Plane[6],
        new Plane[6],
    };

    private static bool _budgetActive;
    private static bool _dirty = true;
    private static bool _runtimeAvailable = true;
    private static int _lastEvaluationFrame = int.MinValue;
    private static int _cameraCount;
    private static int _sceneHandle = int.MinValue;
    private static bool _supportedScene;

    public static void Register(BlockEdit_CustomLight customLight)
    {
        if (!_runtimeAvailable || customLight == null)
            return;

        LightLOD lod = customLight.lightLOD != null
            ? customLight.lightLOD
            : customLight.GetComponent<LightLOD>();
        Light light = lod != null ? lod.GetComponent<Light>() : null!;
        if (lod == null || light == null || (light.type != LightType.Point && light.type != LightType.Spot))
            return;

        int id = customLight.GetInstanceID();
        if (LightsById.TryGetValue(id, out CustomLightState existing))
        {
            if (existing.CustomLight != null)
                return;
            Lights.Remove(existing);
            LightsById.Remove(id);
            LightsByLod.Remove(existing.Lod);
        }

        var state = new CustomLightState
        {
            Id = id,
            CustomLight = customLight,
            Lod = lod,
            Light = light,
            Volumetric = lod.GetComponent<HxVolumetricLight>(),
        };
        Lights.Add(state);
        LightsById.Add(id, state);
        LightsByLod[lod] = state;
        EnforceIds.Add(id); _structureDirty = true;
        LightingRuntime.SetCustomBudgetState(lod, false, true, true, true);
        _dirty = true;
    }

    public static void LateTick()
    {
        if (!_runtimeAvailable)
            return;

        try
        {
            bool shouldApply = ShouldApplyBudget();
            if (!shouldApply)
            {
                if (_budgetActive)
                    RestoreAll();
                return;
            }

            _budgetActive = true;
            if (_dirty || Time.frameCount - _lastEvaluationFrame >= EvaluationIntervalFrames)
                RebuildSelection();
            AuditLights();
            EnforceChanged();
        }
        catch (Exception exception)
        {
            _runtimeAvailable = false;
            PerformanceRuntime.Logger.LogWarning(
                $"Performance module 'custom light budget' disabled: {exception.GetBaseException().Message}");
            try
            {
                RestoreAll();
            }
            catch (Exception restoreException)
            {
                PerformanceRuntime.Logger.LogWarning(
                    $"Custom light state restoration failed: {restoreException.GetBaseException().Message}");
            }
        }
    }

    internal static void InvalidateSelection() => _dirty = true;

    public static void OnOptionsChanged()
    {
        _dirty = true;
        foreach (var state in Lights) EnforceIds.Add(state.Id);
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableCustomLightBudget)
            RestoreAll();
    }

    public static void SceneUnloaded()
    {
        PruneDestroyed();
        RestoreAll();
        Candidates.Clear();
        DirectSelection.Clear();
        VolumetricSelection.Clear();
        ShadowSelection.Clear();
        _sceneHandle = int.MinValue;
        _supportedScene = false;
    }

    public static void Shutdown()
    {
        RestoreAll();
        Lights.Clear();
        LightsById.Clear();
        LightsByLod.Clear(); DynamicLights.Clear(); SelectionLights.Clear(); SpatialEntries.Clear();
        SpatialIndex.Rebuild(SpatialEntries); EnforceIds.Clear(); VisibleIds.Clear();
        _structureDirty = true; _auditCursor = 0;
        Candidates.Clear();
        DirectSelection.Clear();
        VolumetricSelection.Clear();
        ShadowSelection.Clear();
        ClearCameras();
        _sceneHandle = int.MinValue;
        _supportedScene = false;
        _runtimeAvailable = true;
    }

    private static bool ShouldApplyBudget()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableCustomLightBudget)
            return false;

        Scene scene = SceneManager.GetActiveScene();
        if (scene.handle != _sceneHandle)
        {
            _sceneHandle = scene.handle;
            string sceneName = scene.name;
            _supportedScene = string.Equals(sceneName, "GameScene", StringComparison.Ordinal) ||
                              string.Equals(sceneName, "LevelEditor2", StringComparison.Ordinal) ||
                              string.Equals(sceneName, "WorkshopEditor", StringComparison.Ordinal);
        }
        if (!_supportedScene)
            return false;

        PlayerManager manager = PlayerManager.Instance;
        if (manager == null || manager.currentMaster != null && manager.currentMaster.isPhotoMode)
            return false;

        _cameraCount = 0;
        AddCamera(manager.cameraPlayer1);
        AddCamera(manager.cameraPlayer2);
        AddCamera(manager.cameraPlayer3);
        AddCamera(manager.cameraPlayer4);
        if (_cameraCount == 0)
        {
            ClearCameras();
            return false;
        }

        return true;
    }

    private static void AddCamera(Camera camera)
    {
        if (camera == null || !camera.isActiveAndEnabled || camera.cullingMask == 0 ||
            camera.rect.width <= 0f || camera.rect.height <= 0f)
            return;

        for (int index = 0; index < _cameraCount; index++)
        {
            if (Cameras[index] == camera)
                return;
        }

        Cameras[_cameraCount++] = camera;
    }

    private readonly struct LightWork
    {
        public readonly CustomLightState State;
        public readonly BaseState Base;
        public readonly Vector3 Center;
        public readonly float Radius;
        public LightWork(CustomLightState state, BaseState baseState, Vector3 center, float radius)
        { State = state; Base = baseState; Center = center; Radius = radius; }
    }
    private static readonly NumericalJobs InfluenceJobs = new NumericalJobs();
    private static readonly List<LightWork> InfluenceWork = new List<LightWork>();

    private static void RebuildSelection()
    {
        _dirty = false;
        for (int cameraIndex = 0; cameraIndex < _cameraCount; cameraIndex++)
            GeometryUtility.CalculateFrustumPlanes(Cameras[cameraIndex]!, FrustumPlanes[cameraIndex]);

        if (_structureDirty) RebuildSpatialIndex();
        VisibleIds.Clear(); SelectionLights.Clear();
        for (int cameraIndex = 0; cameraIndex < _cameraCount; cameraIndex++)
            SpatialIndex.Query(NumericalJobs.Viewer(Cameras[cameraIndex]!.transform.position,
                Cameras[cameraIndex]!.cullingMask, FrustumPlanes[cameraIndex]), VisibleIds);
        foreach (int id in VisibleIds)
            if (LightsById.TryGetValue(id, out var visible)) SelectionLights.Add(visible);
        SelectionLights.AddRange(DynamicLights);

        Candidates.Clear();
        InfluenceWork.Clear();
        InfluenceJobs.Begin();
        bool prepareJobs = NumericalJobs.Enabled && SelectionLights.Count >= JobBatchPolicy.NumericalThreshold;
        if (prepareJobs)
            for (int cameraIndex = 0; cameraIndex < _cameraCount; cameraIndex++)
                InfluenceJobs.Views.Add(NumericalJobs.Viewer(Cameras[cameraIndex]!.transform.position, Cameras[cameraIndex]!.cullingMask, FrustumPlanes[cameraIndex]));
        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        for (int index = 0; index < SelectionLights.Count; index++)
        {
            CustomLightState state = SelectionLights[index];
            if (!Alive(state)) continue;
            BaseState baseState = EvaluateBudgetBaseState(state, settings, true, true, true);
            var light = state.Light;
            if (!light.gameObject.activeInHierarchy || !baseState.Effective.UnityEnabled) continue;
            float intensity = light.intensity;
            if (intensity <= 0 || !TryCalculateInfluence(light, out Vector3 center, out float radius))
                continue;

            if (prepareJobs)
            {
                var bounds = NumericalJobs.Bounds(new Bounds(center, Vector3.one * (radius * 2f)));
                if (state.IndexedStatic) UpdateBounds(state, bounds);
                InfluenceWork.Add(new LightWork(state, baseState, center, radius));
                InfluenceJobs.Inputs.Add(new NumericCandidate { Id = state.Id, Work = NumericWork.Light,
                    Bounds = bounds,
                    Radius = radius, Intensity = intensity, Mask = light.cullingMask });
                continue;
            }
            if (!CalculateInfluence(state.Light, center, radius, out float score)) continue;

            Candidates.Add(new CustomLightBudgetCandidate(
                state.Id,
                score,
                true,
                state.Volumetric != null && baseState.Effective.VolumetricEnabled,
                baseState.Effective.UnityShadows,
                state.Light.type == LightType.Point ? PointShadowFaceCost : SpotShadowFaceCost,
                state.DirectSelected,
                state.VolumetricSelected,
                state.ShadowSelected));
        }

        if (prepareJobs)
        {
            bool ready = InfluenceJobs.Schedule();
            // Independent maintenance and previous budget enforcement overlap native calculation.
            AuditLights(); EnforceChanged();
            ready = ready && InfluenceJobs.CompleteResults();
            for (int index = 0; index < InfluenceWork.Count; index++)
            {
                LightWork item = InfluenceWork[index];
                CustomLightState state = item.State;
                if (state.Light == null) continue;
                // Static bounds were sampled before scheduling. AuditLights refreshes changed
                // index entries on this same thread. Recheck moving lights after the job.
                bool valid = ready && InfluenceJobs.IsCurrent && InfluenceJobs.Results[index].Id == state.Id &&
                    !InfluenceJobs.Results[index].Uncertain &&
                    (state.IndexedStatic
                        ? state.CachedBounds.Matches(InfluenceJobs.Inputs[index].Bounds)
                        : TryCalculateInfluence(state.Light, out Vector3 center, out float radius) &&
                          center == item.Center && radius == item.Radius) &&
                    state.Light.intensity == InfluenceJobs.Inputs[index].Intensity &&
                    state.Light.cullingMask == InfluenceJobs.Inputs[index].Mask;
                float score;
                if (valid) { if (InfluenceJobs.Results[index].Relevant == 0) continue; score = InfluenceJobs.Results[index].Score; }
                else if (!TryCalculateInfluence(state.Light, out Vector3 currentCenter, out float currentRadius) ||
                    !CalculateInfluence(state.Light, currentCenter, currentRadius, out score)) continue;
                Candidates.Add(new CustomLightBudgetCandidate(state.Id, score, true,
                    state.Volumetric != null && item.Base.Effective.VolumetricEnabled, item.Base.Effective.UnityShadows,
                    state.Light.type == LightType.Point ? PointShadowFaceCost : SpotShadowFaceCost,
                    state.DirectSelected, state.VolumetricSelected, state.ShadowSelected));
            }
            InfluenceWork.Clear();
        }

        PerformanceOptions options = PerformanceRuntime.Options;
        SelectionTouched.Clear();
        SelectionTouched.UnionWith(DirectSelection); SelectionTouched.UnionWith(VolumetricSelection); SelectionTouched.UnionWith(ShadowSelection);
        CustomLightBudgetSelector.SelectUnique(
            Candidates,
            options.MaxCustomDirectLights,
            options.MaxCustomVolumetricLights,
            options.CustomLightShadowFaceBudget,
            DirectSelection,
            VolumetricSelection,
            ShadowSelection, SelectorWorkspace, options.EnableLightSelectionOptimization);

        SelectionTouched.UnionWith(DirectSelection); SelectionTouched.UnionWith(VolumetricSelection); SelectionTouched.UnionWith(ShadowSelection);
        foreach (int id in SelectionTouched)
        {
            if (!LightsById.TryGetValue(id, out var state) || !Alive(state)) continue;
            bool direct = DirectSelection.Contains(id), volume = VolumetricSelection.Contains(id), shadow = ShadowSelection.Contains(id);
            // Filter after selection so adaptive changes cannot promote different direct lights.
            if (AdaptiveRuntime.Quality.Level >= 2 && (shadow || volume))
            {
                float distance = DistanceToNearestViewer(state.Light);
                shadow &= AdaptiveRuntime.Quality.KeepShadow(distance, state.ShadowSelected);
                volume &= AdaptiveRuntime.Quality.KeepVolume(distance, state.VolumetricSelected);
                if (!shadow) ShadowSelection.Remove(id);
                if (!volume) VolumetricSelection.Remove(id);
            }
            if (state.DirectSelected != direct || state.VolumetricSelected != volume || state.ShadowSelected != shadow) EnforceIds.Add(id);
            state.DirectSelected = direct; state.VolumetricSelected = volume; state.ShadowSelected = shadow;
            LightingRuntime.SetCustomBudgetState(
                state.Lod,
                true,
                state.DirectSelected,
                state.VolumetricSelected,
                state.ShadowSelected);
        }

        _lastEvaluationFrame = Time.frameCount;
    }

    private static float DistanceToNearestViewer(Light light)
    {
        if (!TryCalculateInfluence(light, out var center, out float radius)) return 0;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < _cameraCount; i++)
            nearest = Mathf.Min(nearest, (Cameras[i]!.transform.position - center).sqrMagnitude);
        return Mathf.Sqrt(nearest) - radius;
    }

    private static bool CalculateInfluence(Light light, Vector3 center, float radius, out float score)
    {
            var bounds = new Bounds(center, Vector3.one * (radius * 2f));
            score = 0f;
            bool visible = false;
            for (int cameraIndex = 0; cameraIndex < _cameraCount; cameraIndex++)
            {
                if ((light.cullingMask & Cameras[cameraIndex]!.cullingMask) == 0)
                    continue;
                if (!GeometryUtility.TestPlanesAABB(FrustumPlanes[cameraIndex], bounds))
                    continue;

                visible = true;
                float distanceToVolume = Mathf.Max(
                    0f,
                    Vector3.Distance(Cameras[cameraIndex]!.transform.position, center) - radius);
                score = CustomLightBudgetSelector.MaxScore(
                    score,
                    CustomLightBudgetSelector.CalculateInfluenceScore(
                        light.intensity,
                        radius,
                        distanceToVolume));
            }

            return visible;

    }

    private static bool TryCalculateInfluence(Light light, out Vector3 center, out float radius)
    {
        float range = Mathf.Max(0f, light.range);
        if (range <= 0f)
        {
            center = light.transform.position;
            radius = 0f;
            return false;
        }

        if (light.type == LightType.Point)
        {
            center = light.transform.position;
            radius = range;
            return true;
        }

        if (light.type != LightType.Spot)
        {
            center = light.transform.position;
            radius = 0f;
            return false;
        }

        float halfRange = range * 0.5f;
        float halfAngleRadians = Mathf.Min(89f, Mathf.Max(0f, light.spotAngle * 0.5f)) * Mathf.Deg2Rad;
        float coneRadius = Mathf.Tan(halfAngleRadians) * range;
        center = light.transform.position + light.transform.forward * halfRange;
        radius = Mathf.Sqrt(halfRange * halfRange + coneRadius * coneRadius);
        return true;
    }

    private static void EnforceAll(bool applyBudget)
    {
        PlayerManager manager = PlayerManager.Instance;
        if (manager == null)
            return;

        BaseGameSettingsScriptableObject settings = manager.instellingen.Settings;
        for (int index = 0; index < Lights.Count; index++)
        {
            CustomLightState state = Lights[index];
            bool directAllowed = !applyBudget || state.DirectSelected;
            bool volumetricAllowed = !applyBudget || state.VolumetricSelected;
            bool shadowAllowed = !applyBudget || state.ShadowSelected;
            LightingRuntime.SetCustomBudgetState(
                state.Lod,
                applyBudget,
                directAllowed,
                volumetricAllowed,
                shadowAllowed);

            if (!applyBudget)
            {
                if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableVolumetricStateSync)
                    _ = LightingRuntime.SetLightLodState(state.Lod);
                else
                    ApplyVanillaState(state, settings);
                continue;
            }

            ApplyEffectiveState(state, EvaluateBudgetBaseState(
                state,
                settings,
                directAllowed,
                volumetricAllowed,
                shadowAllowed));
        }
    }

    private static BaseState EvaluateBudgetBaseState(
        CustomLightState state,
        BaseGameSettingsScriptableObject settings,
        bool directAllowed,
        bool volumetricAllowed,
        bool shadowAllowed)
    {
        float distance = LightingRuntime.GetPreviousDistance(state.Lod);
        bool withinDistance = distance < settings.lights_distance_streetlamps;
        bool withinShadowDistance = distance < settings.lights_shadow_cast_streetlamps_off;
        LightShadows requestedShadows = GlobalShadowsEnabled(settings) && withinShadowDistance
            ? settings.lights_shadow_streetlamps
            : LightShadows.None;
        EffectiveLightState effective = LightStateEvaluator.Evaluate(new LightStateInputs(
            settings.lights_toggle_streetlamps,
            true,
            withinDistance,
            true,
            settings.graphics_volumetric_light,
            settings.lights_volumetric_streetlamps,
            !state.Lod.overrideDisableVolumetric,
            GlobalShadowsEnabled(settings),
            settings.shadows_volumetric,
            settings.lights_shadow_volumetric_streetlamps,
            requestedShadows != LightShadows.None,
            directAllowed,
            volumetricAllowed,
            shadowAllowed));
        return new BaseState(effective, requestedShadows);
    }

    private static void ApplyEffectiveState(CustomLightState state, BaseState baseState)
    {
        LightingRuntime.SetLightEnabled(state.Light, baseState.Effective.UnityEnabled);
        LightingRuntime.SetLightShadows(
            state.Light,
            baseState.Effective.UnityShadows ? baseState.RequestedShadows : LightShadows.None);
        SetVolumetricState(
            state.Volumetric,
            baseState.Effective.VolumetricEnabled,
            baseState.Effective.VolumetricShadows);
    }

    private static void ApplyVanillaState(
        CustomLightState state,
        BaseGameSettingsScriptableObject settings)
    {
        float distance = LightingRuntime.GetPreviousDistance(state.Lod);
        bool unityEnabled = settings.lights_toggle_streetlamps &&
                            distance < settings.lights_distance_streetlamps;
        LightShadows shadows = unityEnabled && distance < settings.lights_shadow_cast_streetlamps_off
            ? settings.lights_shadow_streetlamps
            : LightShadows.None;
        bool volumetricEnabled = settings.lights_volumetric_streetlamps &&
                                 !state.Lod.overrideDisableVolumetric;
        bool volumetricShadows = volumetricEnabled &&
                                 settings.shadows_volumetric &&
                                 settings.lights_shadow_volumetric_streetlamps;
        LightingRuntime.SetLightEnabled(state.Light, unityEnabled);
        LightingRuntime.SetLightShadows(state.Light, shadows);
        SetVolumetricState(state.Volumetric, volumetricEnabled, volumetricShadows);
    }

    private static void SetVolumetricState(
        HxVolumetricLight? volumetric,
        bool enabled,
        bool shadows)
    {
        if (volumetric == null)
            return;
        if (volumetric.enabled != enabled)
            volumetric.enabled = enabled;
        if (volumetric.Shadows != shadows)
            volumetric.Shadows = shadows;
        if (volumetric.ShadowCasting != shadows)
            volumetric.ShadowCasting = shadows;
    }

    private static void RestoreAll()
    {
        PruneDestroyed();
        _budgetActive = false;
        for (int index = 0; index < Lights.Count; index++)
        {
            CustomLightState state = Lights[index];
            state.DirectSelected = false;
            state.VolumetricSelected = false;
            state.ShadowSelected = false;
            LightingRuntime.SetCustomBudgetState(state.Lod, false, true, true, true);
        }
        EnforceAll(false);
        DirectSelection.Clear();
        VolumetricSelection.Clear();
        ShadowSelection.Clear();
        ClearCameras();
        _dirty = true;
        _lastEvaluationFrame = int.MinValue;
        EnforceIds.Clear();
    }

    private static void PruneDestroyed()
    {
        for (int index = Lights.Count - 1; index >= 0; index--)
        {
            CustomLightState state = Lights[index];
            if (state.CustomLight != null && state.Lod != null && state.Light != null)
                continue;
            Lights.RemoveAt(index);
            LightsById.Remove(state.Id);
            LightsByLod.Remove(state.Lod!); _structureDirty = true;
            DirectSelection.Remove(state.Id);
            VolumetricSelection.Remove(state.Id);
            ShadowSelection.Remove(state.Id);
        }
    }

    public static void Notify(LightLOD lod, bool propertiesChanged = true)
    {
        if (lod == null || !LightsByLod.TryGetValue(lod, out var state)) return;
        EnforceIds.Add(state.Id);
        if (state.IndexedStatic && Alive(state)) RefreshBounds(state);
        if (propertiesChanged) _dirty = true;
    }

    private static bool Alive(CustomLightState state) => state.CustomLight != null && state.Lod != null && state.Light != null;
    private static bool IsStatic(CustomLightState state) => state.CustomLight.gameObject.isStatic && state.Light.gameObject.isStatic;
    private static NumericBounds BoundsOf(CustomLightState state)
    {
        TryCalculateInfluence(state.Light, out var center, out float radius);
        return NumericalJobs.Bounds(new Bounds(center, Vector3.one * (radius * 2)));
    }
    private static void RebuildSpatialIndex()
    {
        SpatialEntries.Clear(); DynamicLights.Clear();
        foreach (var state in Lights)
        {
            if (!Alive(state)) continue;
            state.IndexedStatic = IsStatic(state);
            if (!state.IndexedStatic) { DynamicLights.Add(state); continue; }
            state.CachedBounds = BoundsOf(state);
            SpatialEntries.Add(new LightSpatialEntry(state.Id, state.CachedBounds));
        }
        SpatialIndex.Rebuild(SpatialEntries); _structureDirty = false;
    }
    private static void RefreshBounds(CustomLightState state)
    {
        UpdateBounds(state, BoundsOf(state));
    }
    private static void UpdateBounds(CustomLightState state, NumericBounds bounds)
    {
        if (state.CachedBounds.Matches(bounds)) return;
        state.CachedBounds = bounds; SpatialIndex.Update(state.Id, bounds); _dirty = true;
    }
    private static void AuditLights()
    {
        if (_lastAuditFrame == Time.frameCount) return;
        _lastAuditFrame = Time.frameCount;
        int count = Math.Min(64, Lights.Count);
        for (int index = 0; index < count && Lights.Count != 0; index++)
        {
            if (_auditCursor >= Lights.Count) _auditCursor = 0;
            var state = Lights[_auditCursor];
            if (!Alive(state))
            {
                Lights.RemoveAt(_auditCursor); LightsById.Remove(state.Id); LightsByLod.Remove(state.Lod);
                DirectSelection.Remove(state.Id); VolumetricSelection.Remove(state.Id); ShadowSelection.Remove(state.Id);
                _structureDirty = true; _dirty = true; continue;
            }
            if (state.IndexedStatic != IsStatic(state)) { _structureDirty = true; _dirty = true; }
            else if (state.IndexedStatic) RefreshBounds(state);
            EnforceIds.Add(state.Id); _auditCursor++;
        }
    }
    private static void EnforceChanged()
    {
        if (PlayerManager.Instance == null) return;
        var settings = PlayerManager.Instance.instellingen.Settings;
        foreach (int id in EnforceIds)
        {
            if (!LightsById.TryGetValue(id, out var state) || !Alive(state)) continue;
            LightingRuntime.SetCustomBudgetState(state.Lod, true, state.DirectSelected, state.VolumetricSelected, state.ShadowSelected);
            ApplyEffectiveState(state, EvaluateBudgetBaseState(state, settings, state.DirectSelected, state.VolumetricSelected, state.ShadowSelected));
        }
        EnforceIds.Clear();
    }

    private static void ClearCameras()
    {
        for (int index = 0; index < Cameras.Length; index++)
            Cameras[index] = null;
        _cameraCount = 0;
    }

    private static bool GlobalShadowsEnabled(BaseGameSettingsScriptableObject settings)
        => (int)settings.shadow_quality != 0;
}
