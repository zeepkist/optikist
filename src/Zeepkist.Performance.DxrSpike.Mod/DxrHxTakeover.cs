using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrHxTakeover : IDisposable
{
    private readonly ManualLogSource _logger;
    private readonly List<HxVolumetricCamera> _cameras = new List<HxVolumetricCamera>(4);
    private readonly List<HxVolumetricLight> _lights = new List<HxVolumetricLight>(256);
    private readonly List<HxVolumetricRenderCallback> _callbacks = new List<HxVolumetricRenderCallback>(8);
    private readonly List<HxDensityVolume> _densityVolumes = new List<HxDensityVolume>(8);
    private readonly List<HxVolumetricParticleSystem> _particleSystems = new List<HxVolumetricParticleSystem>(16);
    private readonly Dictionary<int, bool> _desiredCameras = new Dictionary<int, bool>();
    private readonly Dictionary<int, bool> _desiredLights = new Dictionary<int, bool>();
    private readonly Dictionary<int, bool> _desiredCallbacks = new Dictionary<int, bool>();
    private readonly Dictionary<int, PerformanceBudgetState> _performanceBudgets =
        new Dictionary<int, PerformanceBudgetState>();

    private Camera? _activeUnityCamera;
    private HxVolumetricCamera? _activeHxCamera;
    private bool _registryDirty = true;
    private bool _mutating;
    private bool _customFaulted;
    private DxrHxFallbackReason _lastLoggedReason = (DxrHxFallbackReason)(-1);

    public DxrHxTakeover(ManualLogSource logger) => _logger = logger;

    public DxrHxTakeoverStage Stage { get; private set; }
    public bool OwnsRendering => Stage == DxrHxTakeoverStage.Owned;
    public HxVolumetricCamera? ActiveCamera => _activeHxCamera;
    public IReadOnlyList<HxVolumetricLight> Lights => _lights;
    public DxrHxFallbackReason FallbackReason { get; private set; }

    public DxrHxFallbackReason Preflight(Camera camera, bool requested, bool shadersReady, bool hooksReady)
    {
        if (!requested)
        {
            FallbackReason = DxrHxFallbackReason.None;
            return FallbackReason;
        }
        if (_customFaulted)
        {
            FallbackReason = DxrHxFallbackReason.CustomFailure;
            return FallbackReason;
        }

        if (_registryDirty || !ReferenceEquals(_activeUnityCamera, camera))
            RefreshRegistry(camera);
        if (!VanillaVolumetricsEnabled())
        {
            FallbackReason = DxrHxFallbackReason.None;
            return FallbackReason;
        }

        bool dummy = false;
        bool projector = false;
        bool area = false;
        bool unsupportedCookie = false;
        bool unknown = false;
        for (int index = 0; index < _lights.Count; index++)
        {
            HxVolumetricLight hx = _lights[index];
            if (hx == null || !IsDesiredEnabled(hx) || !hx.gameObject.activeInHierarchy)
                continue;
            Light unityLight = hx.GetComponent<Light>();
            HxDummyLight dummyLight = hx.GetComponent<HxDummyLight>();
            Projector projectorLight = hx.GetComponent<Projector>();
            if (unityLight != null && !IsUnityLightContributing(hx, unityLight))
                continue;
            if (unityLight == null && dummyLight != null && !dummyLight.enabled)
                continue;
            if (unityLight == null && projectorLight != null && !projectorLight.enabled)
                continue;
            dummy |= dummyLight != null;
            projector |= projectorLight != null;
            if (unityLight == null)
            {
                unknown |= dummyLight == null && projectorLight == null;
                continue;
            }
            area |= unityLight.type == LightType.Area;
            unsupportedCookie |= unityLight.cookie != null && !(unityLight.cookie is Texture2D);
            unknown |= unityLight.type != LightType.Directional &&
                unityLight.type != LightType.Point &&
                unityLight.type != LightType.Spot &&
                unityLight.type != LightType.Area;
        }

        bool densityVolume = HasEnabled(_densityVolumes);
        bool particles = HasEnabled(_particleSystems);
        var input = new DxrHxPreflightInput(
            _activeHxCamera != null,
            shadersReady,
            hooksReady,
            dummy,
            projector,
            area,
            densityVolume,
            _activeHxCamera != null && _activeHxCamera.ParticleDensitySupport,
            particles,
            _activeHxCamera != null && _activeHxCamera.TransparencySupport,
            unsupportedCookie,
            unknown);
        FallbackReason = DxrHxPreflight.Evaluate(input);
        if (FallbackReason != _lastLoggedReason)
        {
            _lastLoggedReason = FallbackReason;
            if (FallbackReason != DxrHxFallbackReason.None)
                _logger.LogWarning($"DXR volumetric takeover unavailable; full Hx fallback active: {Describe(FallbackReason)}.");
            else
                _logger.LogInfo($"DXR Hx preflight passed: {_lights.Count} light components mirrored.");
        }
        return FallbackReason;
    }

    public void Advance(bool requested, bool outputReady)
    {
        DxrHxTakeoverStage next = DxrHxTakeoverPolicy.Next(Stage, requested, FallbackReason, outputReady);
        if (next == Stage)
        {
            if (next == DxrHxTakeoverStage.Owned)
                EnforceDisabled();
            return;
        }

        if (next == DxrHxTakeoverStage.Owned)
        {
            Stage = next;
            EnforceDisabled();
            _logger.LogInfo("DXR volumetric output ready; all participating Hx rendering disabled.");
            return;
        }

        if (Stage == DxrHxTakeoverStage.Owned)
            Restore();
        Stage = next;
    }

    public bool IsDesiredEnabled(HxVolumetricLight hx)
    {
        if (hx == null)
            return false;
        if (!OwnsRendering)
            return hx.enabled;
        return _desiredLights.TryGetValue(hx.GetInstanceID(), out bool desired) && desired;
    }

    public bool IsPerformanceBudgetVolumetricAllowed(LightLOD lod)
        => !_performanceBudgets.TryGetValue(lod.GetInstanceID(), out PerformanceBudgetState state) ||
           !state.Active || state.VolumetricAllowed;

    public bool IsPerformanceBudgetDirectAllowed(LightLOD lod)
        => !_performanceBudgets.TryGetValue(lod.GetInstanceID(), out PerformanceBudgetState state) ||
           !state.Active || state.DirectAllowed;

    public bool IsPerformanceBudgetShadowAllowed(LightLOD lod)
        => !_performanceBudgets.TryGetValue(lod.GetInstanceID(), out PerformanceBudgetState state) ||
           !state.Active || state.ShadowAllowed;

    public void ObservePerformanceBudget(
        LightLOD lod,
        bool active,
        bool directAllowed,
        bool volumetricAllowed,
        bool shadowAllowed)
    {
        if (lod == null)
            return;
        _performanceBudgets[lod.GetInstanceID()] = new PerformanceBudgetState(
            active,
            directAllowed,
            volumetricAllowed,
            shadowAllowed);
    }

    public bool ObserveLifecycle(MonoBehaviour component, string methodName)
    {
        if (_mutating || component == null)
            return false;

        bool destroyed = string.Equals(methodName, "OnDestroy", StringComparison.Ordinal);
        bool enabled = string.Equals(methodName, "OnEnable", StringComparison.Ordinal);
        int id = component.GetInstanceID();
        bool registryChanged = false;
        if (component is HxVolumetricLight light)
        {
            bool known = _desiredLights.ContainsKey(id);
            if (destroyed)
                _desiredLights.Remove(id);
            else
                _desiredLights[id] = enabled;
            registryChanged = destroyed || !known;
            _registryDirty |= registryChanged;
            if (enabled && OwnsRendering)
                SetEnabled(light, false);
        }
        else if (component is HxVolumetricCamera camera)
        {
            bool known = _desiredCameras.ContainsKey(id);
            if (destroyed)
                _desiredCameras.Remove(id);
            else
                _desiredCameras[id] = enabled;
            registryChanged = destroyed || !known;
            _registryDirty |= registryChanged;
            if (enabled && OwnsRendering)
                SetEnabled(camera, false);
        }
        else if (component is HxVolumetricRenderCallback callback)
        {
            bool known = _desiredCallbacks.ContainsKey(id);
            if (destroyed)
                _desiredCallbacks.Remove(id);
            else
                _desiredCallbacks[id] = enabled;
            registryChanged = destroyed || !known;
            _registryDirty |= registryChanged;
            if (enabled && OwnsRendering)
                SetEnabled(callback, false);
        }
        else
        {
            _registryDirty = true;
            registryChanged = true;
        }
        return registryChanged;
    }

    public void Invalidate()
    {
        _registryDirty = true;
    }

    public void ResetFailure() => _customFaulted = false;

    public void ReportCustomFailure(string message)
    {
        _customFaulted = true;
        FallbackReason = DxrHxFallbackReason.CustomFailure;
        Restore();
        if (_lastLoggedReason != FallbackReason)
        {
            _lastLoggedReason = FallbackReason;
            _logger.LogWarning($"DXR volumetric takeover failed; full Hx fallback active: {message}");
        }
    }

    public void Restore()
    {
        if (Stage != DxrHxTakeoverStage.Owned)
            return;

        Stage = DxrHxTakeoverStage.Vanilla;
        _mutating = true;
        try
        {
            for (int index = 0; index < _lights.Count; index++)
            {
                HxVolumetricLight light = _lights[index];
                if (light != null && _desiredLights.TryGetValue(light.GetInstanceID(), out bool enabled))
                    light.enabled = enabled;
            }
            for (int index = 0; index < _cameras.Count; index++)
            {
                HxVolumetricCamera camera = _cameras[index];
                if (camera != null && _desiredCameras.TryGetValue(camera.GetInstanceID(), out bool enabled))
                    camera.enabled = enabled && VanillaVolumetricsEnabled();
            }
            for (int index = 0; index < _callbacks.Count; index++)
            {
                HxVolumetricRenderCallback callback = _callbacks[index];
                if (callback != null && _desiredCallbacks.TryGetValue(callback.GetInstanceID(), out bool enabled))
                    callback.enabled = enabled && VanillaVolumetricsEnabled();
            }
        }
        finally
        {
            _mutating = false;
        }
        _logger.LogInfo("DXR Hx ownership released; vanilla Hx component state restored.");
    }

    public void Dispose()
    {
        Restore();
        _cameras.Clear();
        _lights.Clear();
        _callbacks.Clear();
        _densityVolumes.Clear();
        _particleSystems.Clear();
        _desiredCameras.Clear();
        _desiredLights.Clear();
        _desiredCallbacks.Clear();
        _performanceBudgets.Clear();
        _activeUnityCamera = null;
        _activeHxCamera = null;
        _registryDirty = true;
        _customFaulted = false;
    }

    private void RefreshRegistry(Camera camera)
    {
        _activeUnityCamera = camera;
        _activeHxCamera = camera.GetComponent<HxVolumetricCamera>();
        _cameras.Clear();
        _lights.Clear();
        _callbacks.Clear();
        _densityVolumes.Clear();
        _particleSystems.Clear();

        Scene scene = SceneManager.GetActiveScene();
        AddRelevant(Resources.FindObjectsOfTypeAll<HxVolumetricCamera>(), scene, _cameras, _desiredCameras);
        AddRelevant(Resources.FindObjectsOfTypeAll<HxVolumetricLight>(), scene, _lights, _desiredLights);
        AddRelevant(Resources.FindObjectsOfTypeAll<HxVolumetricRenderCallback>(), scene, _callbacks, _desiredCallbacks);
        AddRelevant(Resources.FindObjectsOfTypeAll<HxDensityVolume>(), scene, _densityVolumes);
        AddRelevant(Resources.FindObjectsOfTypeAll<HxVolumetricParticleSystem>(), scene, _particleSystems);
        _registryDirty = false;
    }

    private void EnforceDisabled()
    {
        _mutating = true;
        try
        {
            for (int index = 0; index < _callbacks.Count; index++)
                SetEnabled(_callbacks[index], false);
            for (int index = 0; index < _cameras.Count; index++)
            {
                HxVolumetricCamera camera = _cameras[index];
                if (camera == null)
                    continue;
                camera.ReleaseLightBuffers();
                SetEnabled(camera, false);
            }
            for (int index = 0; index < _lights.Count; index++)
            {
                HxVolumetricLight light = _lights[index];
                if (light == null)
                    continue;
                light.ReleaseBuffer();
                SetEnabled(light, false);
            }
        }
        finally
        {
            _mutating = false;
        }
    }

    private void SetEnabled(Behaviour behaviour, bool enabled)
    {
        if (behaviour != null && behaviour.enabled != enabled)
        {
            bool previous = _mutating;
            _mutating = true;
            try
            {
                behaviour.enabled = enabled;
            }
            finally
            {
                _mutating = previous;
            }
        }
    }

    private static void AddRelevant<T>(
        T[] found,
        Scene scene,
        List<T> destination,
        Dictionary<int, bool> desired)
        where T : Behaviour
    {
        for (int index = 0; index < found.Length; index++)
        {
            T component = found[index];
            if (component == null || component.gameObject.scene != scene)
                continue;
            destination.Add(component);
            int id = component.GetInstanceID();
            if (!desired.ContainsKey(id))
                desired.Add(id, component.enabled);
        }
    }

    private static void AddRelevant<T>(T[] found, Scene scene, List<T> destination)
        where T : Behaviour
    {
        for (int index = 0; index < found.Length; index++)
        {
            T component = found[index];
            if (component != null && component.gameObject.scene == scene)
                destination.Add(component);
        }
    }

    private static bool HasEnabled<T>(List<T> components) where T : Behaviour
    {
        for (int index = 0; index < components.Count; index++)
        {
            T component = components[index];
            if (component != null && component.enabled && component.gameObject.activeInHierarchy)
                return true;
        }
        return false;
    }

    private static bool VanillaVolumetricsEnabled()
    {
        PlayerManager manager = PlayerManager.Instance;
        SkyboxManager skybox = SkyboxManager.Current;
        return manager != null && manager.instellingen != null &&
            manager.instellingen.Settings.graphics_volumetric_light &&
            (skybox == null || !skybox.simulateLofi);
    }

    private bool IsUnityLightContributing(HxVolumetricLight hx, Light light)
    {
        if (!light.enabled || !light.gameObject.activeInHierarchy)
            return false;
        LightLOD lod = hx.GetComponent<LightLOD>();
        if (lod == null)
            return true;
        PlayerManager manager = PlayerManager.Instance;
        if (manager == null || manager.instellingen == null || lod.overrideDisableVolumetric)
            return false;
        GameSettingsScriptableObject settings = manager.instellingen.Settings;
        bool category;
        switch (lod.thisLightType)
        {
            case LightLOD.LightLODEnumThing.Directional:
                category = settings.lights_volumetric_direction;
                break;
            case LightLOD.LightLODEnumThing.Streetlamp:
                category = settings.lights_toggle_streetlamps && settings.lights_volumetric_streetlamps;
                break;
            case LightLOD.LightLODEnumThing.Zeepkist:
                category = settings.lights_toggle_zeepkists && settings.lights_volumetric_zeepkist &&
                           (!lod.isOnlinePlayer || !settings.online_disable_zeepkist_lights);
                break;
            case LightLOD.LightLODEnumThing.StaticDetail:
                category = settings.lights_toggle_details_static && settings.lights_volumetric_details_static;
                break;
            case LightLOD.LightLODEnumThing.DynamicDetail:
                category = settings.lights_toggle_details_dynamic && settings.lights_volumetric_details_dynamic;
                break;
            default:
                category = false;
                break;
        }
        return category && IsPerformanceBudgetDirectAllowed(lod) &&
               IsPerformanceBudgetVolumetricAllowed(lod);
    }

    private static string Describe(DxrHxFallbackReason reason)
    {
        switch (reason)
        {
            case DxrHxFallbackReason.MissingCamera: return "active camera has no HxVolumetricCamera";
            case DxrHxFallbackReason.MissingShaders: return "required custom DXR shaders are unavailable";
            case DxrHxFallbackReason.MissingHooks: return "required Hx lifecycle/render guard patches are unavailable";
            case DxrHxFallbackReason.CustomFailure: return "custom volumetric renderer failed";
            case DxrHxFallbackReason.DummyLight: return "enabled HxDummyLight detected";
            case DxrHxFallbackReason.ProjectorLight: return "enabled Hx projector detected";
            case DxrHxFallbackReason.AreaLight: return "enabled Hx area light detected";
            case DxrHxFallbackReason.DensityVolume: return "enabled HxDensityVolume detected";
            case DxrHxFallbackReason.ParticleDensity: return "Hx particle-density support is enabled";
            case DxrHxFallbackReason.VolumetricParticleSystem: return "enabled HxVolumetricParticleSystem detected";
            case DxrHxFallbackReason.Transparency: return "Hx transparency support is enabled";
            case DxrHxFallbackReason.UnsupportedCookie: return "enabled Hx light uses an unsupported non-2D cookie";
            case DxrHxFallbackReason.UnknownLightType: return "unknown enabled Hx light source detected";
            default: return "none";
        }
    }

    private readonly struct PerformanceBudgetState
    {
        public PerformanceBudgetState(
            bool active,
            bool directAllowed,
            bool volumetricAllowed,
            bool shadowAllowed)
        {
            Active = active;
            DirectAllowed = directAllowed;
            VolumetricAllowed = volumetricAllowed;
            ShadowAllowed = shadowAllowed;
        }

        public bool Active { get; }
        public bool DirectAllowed { get; }
        public bool VolumetricAllowed { get; }
        public bool ShadowAllowed { get; }
    }
}
