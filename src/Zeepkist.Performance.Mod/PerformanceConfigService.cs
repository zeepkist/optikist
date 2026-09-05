using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings;

namespace ZeepCentraal.ZeepkistPerformance;

internal sealed class PerformanceConfigService : IDisposable
{
    private const string GeneralSection = "1. General";
    private const string LoadingSection = "2. Loading";
    private const string OnlineGhostsSection = "3. Online Ghosts";
    private const string LightingSection = "4. Lighting";
    private const string ReflectionsSection = "5. Reflections";
    private const string ExperimentalSection = "6. Experimental";
    private const string DiagnosticsSection = "7. Diagnostics";

    private readonly List<Action> _unsubscribeActions = new List<Action>();

    private readonly ConfigEntry<bool> _enabled;

    private readonly ConfigEntry<bool> _enableMetadataCache;
    private readonly ConfigEntry<bool> _enableLevelLoadBatching;
    private readonly ConfigEntry<int> _levelLoadBudgetMs;
    private readonly ConfigEntry<bool> _enableFastLegacyCsvParser;

    private readonly ConfigEntry<bool> _enableInterpolationPooling;
    private readonly ConfigEntry<bool> _enableFadeMaterialCaching;
    private readonly ConfigEntry<bool> _enableDisabledParticleSuspension;
    private readonly ConfigEntry<bool> _enableDisabledRagdollSuspension;

    private readonly ConfigEntry<bool> _enableVolumetricStateSync;
    private readonly ConfigEntry<bool> _enableInactiveVolumetricLightSuspension;
    private readonly ConfigEntry<bool> _enableIdleLampWatcherSuspension;
    private readonly ConfigEntry<bool> _enableLogicLightChangeDetection;
    private readonly ConfigEntry<bool> _enableCustomLightBudget;
    private readonly ConfigEntry<int> _maxCustomDirectLights;
    private readonly ConfigEntry<int> _maxCustomVolumetricLights;
    private readonly ConfigEntry<int> _customLightShadowFaceBudget;

    private readonly ConfigEntry<bool> _enableReflectionStateGuards;
    private readonly ConfigEntry<bool> _enableOwnedCubemapCleanup;
    private readonly ConfigEntry<int> _reflectedSkyCubemapResolution;

    private readonly ConfigEntry<bool> _enableDistantWheelPhysicsLod;
    private readonly ConfigEntry<float> _wheelPhysicsLodStartDistance;
    private readonly ConfigEntry<int> _distantWheelRaycastInterval;
    private readonly ConfigEntry<bool> _enableRealtimeProbeThrottling;
    private readonly ConfigEntry<int> _realtimeProbeUpdatesPerSecond;
    private readonly ConfigEntry<float> _realtimeProbeMovementThreshold;
    private readonly ConfigEntry<bool> _enableScriptedProbeTimeSlicing;
    private readonly ConfigEntry<bool> _enableCameraOriginRacerReflections;
    private readonly ConfigEntry<bool> _enableStaticLevelMeshCombining;
    private readonly ConfigEntry<int> _staticMeshCombineChunkSize;
    private readonly ConfigEntry<int> _staticMeshCombineBuildBudgetMs;
    private readonly ConfigEntry<int> _staticMeshCombineMinRenderers;
    private readonly ConfigEntry<bool> _enableDynamicOcclusionCulling;
    private readonly ConfigEntry<int> _dynamicOcclusionDepthResolution;
    private readonly ConfigEntry<int> _dynamicOcclusionQueriesPerCamera;
    private readonly ConfigEntry<int> _dynamicOcclusionQueryIntervalFrames;
    private readonly ConfigEntry<float> _dynamicOcclusionMinimumDistance;
    private readonly ConfigEntry<bool> _enableLightLodScheduler;
    private readonly ConfigEntry<int> _lightLodIntervalFrames;

    private readonly ConfigEntry<bool> _logStartupSummary;
    private bool _settingsUiRegistered;

    public PerformanceConfigService(ConfigFile config)
    {
        _enabled = Bind(config, GeneralSection, "1. Enabled", true,
            "Enable all performance patches.");

        _enableMetadataCache = Bind(config, LoadingSection, "1. Metadata Cache", true,
            "Cache level-list metadata between launches.");
        _enableLevelLoadBatching = Bind(config, LoadingSection, "2. Level-Load Batching", true,
            "Load blocks until frame budget expires.");
        _levelLoadBudgetMs = Bind(config, LoadingSection, "3. Level-Load Budget (ms)", 8,
            Range("Main-thread block construction budget per loading frame.", 1, 50));
        _enableFastLegacyCsvParser = Bind(config, LoadingSection, "4. Fast Legacy CSV Parser", true,
            "Use allocation-reduced parser for valid legacy rows.");

        _enableInterpolationPooling = Bind(config, OnlineGhostsSection, "1. Interpolation Pooling", true,
            "Reuse received transform state objects.");
        _enableFadeMaterialCaching = Bind(config, OnlineGhostsSection, "2. Fade Material Caching", true,
            "Reuse renderer material arrays while ghosts fade.");
        _enableDisabledParticleSuspension = Bind(config, OnlineGhostsSection, "3. Suspend Disabled Particles", true,
            "Do not retain remote particle pools while vanilla remote particles are disabled.");
        _enableDisabledRagdollSuspension = Bind(config, OnlineGhostsSection, "4. Suspend Disabled Ragdolls", true,
            "Make remote ragdoll bodies kinematic while vanilla online physics is disabled.");

        _enableVolumetricStateSync = Bind(config, LightingSection, "1. Volumetric State Sync", true,
            "Apply global, category, light, and shadow state together.");
        _enableInactiveVolumetricLightSuspension = Bind(config, LightingSection, "2. Suspend Inactive Volumetric Lights", true,
            "Remove inactive Hx lights from global sets and octrees.");
        _enableIdleLampWatcherSuspension = Bind(config, LightingSection, "3. Suspend Idle Lamp Watchers", true,
            "Disable scale polling on lamps that do not scale.");
        _enableLogicLightChangeDetection = Bind(config, LightingSection, "4. Logic-Light Change Detection", true,
            "Skip unchanged logic-lamp native property writes.");
        _enableCustomLightBudget = Bind(config, LightingSection, "5. Custom-Light Visibility Budget", true,
            "Limit visible custom point and spot light rendering. Photo mode bypasses this budget.");
        _maxCustomDirectLights = Bind(config, LightingSection, "6. Max Direct Custom Lights", 48,
            Range("Maximum custom Unity lights affecting gameplay and editor cameras. Zero keeps only emissive meshes.", 0, 256));
        _maxCustomVolumetricLights = Bind(config, LightingSection, "7. Max Volumetric Custom Lights", 12,
            Range("Maximum selected custom lights registered with Hx volumetric rendering.", 0, 128));
        _customLightShadowFaceBudget = Bind(config, LightingSection, "8. Custom-Light Shadow Faces", 12,
            Range("Shadow-map budget: spot lights cost one face; point lights cost six.", 0, 384));

        _enableReflectionStateGuards = Bind(config, ReflectionsSection, "1. Reflection State Guards", true,
            "Skip duplicate position and unfinished render requests.");
        _enableOwnedCubemapCleanup = Bind(config, ReflectionsSection, "2. Owned Cubemap Cleanup", true,
            "Destroy runtime sky cubemaps after owning scene unloads.");
        _reflectedSkyCubemapResolution = Bind(config, ReflectionsSection, "3. Reflected Sky Resolution", 2048,
            new ConfigDescription(
                "Cubemap resolution. 2048 preserves vanilla quality.",
                new AcceptableValueList<int>(256, 512, 1024, 2048)));

        _enableDistantWheelPhysicsLod = Bind(config, ExperimentalSection, "1. Distant Wheel Physics LOD", false,
            "Throttle only distant remote suspension raycasts.");
        _wheelPhysicsLodStartDistance = Bind(config, ExperimentalSection, "2. Wheel LOD Start Distance", 40f,
            Range("Distance where remote suspension raycasts begin throttling.", 5f, 500f));
        _distantWheelRaycastInterval = Bind(config, ExperimentalSection, "3. Distant Wheel Raycast Interval", 4,
            Range("Frames between distant suspension raycasts.", 2, 16));
        _enableRealtimeProbeThrottling = Bind(config, ExperimentalSection, "4. Realtime Probe Throttling", false,
            "Switch realtime probe to script-driven updates.");
        _realtimeProbeUpdatesPerSecond = Bind(config, ExperimentalSection, "5. Realtime Probe Updates Per Second", 10,
            Range("Maximum scripted realtime reflection updates per second.", 1, 60));
        _realtimeProbeMovementThreshold = Bind(config, ExperimentalSection, "6. Probe Movement Threshold", 1f,
            Range("Movement that requests an immediate probe render.", 0.05f, 100f));
        _enableScriptedProbeTimeSlicing = Bind(config, ExperimentalSection, "7. Scripted Probe Time Slicing", false,
            "Render one cubemap face per frame for scripted probes.");
        _enableCameraOriginRacerReflections = Bind(config, ExperimentalSection, "7.1 Camera-Origin Racer Reflections", false,
            "Capture realtime reflections from the active camera and include only the local soapbox and character.");
        _enableStaticLevelMeshCombining = Bind(config, ExperimentalSection, "7.2 Static Level Mesh Combining", false,
            "Combine conservative groups of static gameplay meshes on the next level load.");
        _staticMeshCombineChunkSize = Bind(config, ExperimentalSection, "7.3 Static Mesh Chunk Size", 64,
            new ConfigDescription(
                "Horizontal spatial chunk size in metres. Smaller chunks preserve finer culling.",
                new AcceptableValueList<int>(32, 64, 128, 256)));
        _staticMeshCombineBuildBudgetMs = Bind(config, ExperimentalSection, "7.4 Static Mesh Build Budget (ms)", 4,
            Range("Main-thread discovery and mesh-construction budget per loading frame.", 1, 20));
        _staticMeshCombineMinRenderers = Bind(config, ExperimentalSection, "7.5 Static Mesh Minimum Renderers", 4,
            Range("Minimum compatible renderers required for each combined output.", 2, 64));
        _enableDynamicOcclusionCulling = Bind(config, ExperimentalSection, "7.6 Dynamic Occlusion Culling", false,
            "Cull opaque level meshes confirmed hidden by every active gameplay camera.");
        _dynamicOcclusionDepthResolution = Bind(config, ExperimentalSection, "7.7 Dynamic Occlusion Depth Resolution", 512,
            new ConfigDescription(
                "Square Hi-Z depth-buffer resolution. Higher values improve precision at additional GPU cost.",
                new AcceptableValueList<int>(256, 512, 1024)));
        _dynamicOcclusionQueriesPerCamera = Bind(config, ExperimentalSection, "7.8 Dynamic Occlusion Queries Per Camera", 2048,
            Range("Maximum renderer bounds tested by each active gameplay camera per query frame.", 128, 8192));
        _dynamicOcclusionQueryIntervalFrames = Bind(config, ExperimentalSection, "7.9 Dynamic Occlusion Query Interval", 2,
            Range("Frames between GPU occlusion queries for each camera.", 1, 8));
        _dynamicOcclusionMinimumDistance = Bind(config, ExperimentalSection, "7.10 Dynamic Occlusion Minimum Distance", 15f,
            Range("Renderers nearer than this distance are never occlusion-suppressed.", 0f, 100f));
        _enableLightLodScheduler = Bind(config, ExperimentalSection, "8. Deterministic Light LOD", false,
            "Replace random far-light polling with fixed phases.");
        _lightLodIntervalFrames = Bind(config, ExperimentalSection, "9. Light LOD Interval", 4,
            Range("Frames between far-light distance checks.", 2, 16));

        _logStartupSummary = Bind(config, DiagnosticsSection, "1. Startup Summary", true,
            "Log enabled modules and normalized budgets at startup.");

        RefreshOptions();
    }

    public void RegisterSettingsUi(Plugin plugin)
    {
        if (_settingsUiRegistered)
            return;

        SettingsApi.ConfigureModSettingsTabs(plugin, builder =>
        {
            builder.Tab("General", GeneralSection, LoadingSection);
            builder.Tab("Online Ghosts", OnlineGhostsSection);
            builder.Tab("Lighting", LightingSection);
            builder.Tab("Reflections", ReflectionsSection);
            builder.Tab("Experimental", ExperimentalSection);
            builder.Tab("Diagnostics", DiagnosticsSection);
        });
        _settingsUiRegistered = true;
    }

    public void ClearSettingsUi()
    {
        SettingsApi.ClearModSettingsTabs(Plugin.PluginGuid);
        _settingsUiRegistered = false;
    }

    public PerformanceOptions Options { get; } = new PerformanceOptions();
    public event Action? Changed;

    public void Dispose()
    {
        foreach (Action unsubscribe in _unsubscribeActions)
            unsubscribe();
    }

    private ConfigEntry<T> Bind<T>(ConfigFile config, string section, string key, T defaultValue, string description)
        => Bind(config, section, key, defaultValue, new ConfigDescription(description));

    private ConfigEntry<T> Bind<T>(ConfigFile config, string section, string key, T defaultValue, ConfigDescription description)
    {
        ConfigEntry<T> entry = config.Bind(section, key, defaultValue, description);
        entry.SettingChanged += OnSettingChanged;
        _unsubscribeActions.Add(() => entry.SettingChanged -= OnSettingChanged);
        return entry;
    }

    private static ConfigDescription Range<T>(string description, T minimum, T maximum)
        where T : IComparable
        => new ConfigDescription(description, new AcceptableValueRange<T>(minimum, maximum));

    private void OnSettingChanged(object sender, EventArgs args)
    {
        RefreshOptions();
        Changed?.Invoke();
    }

    private void RefreshOptions()
    {
        Options.Enabled = _enabled.Value;

        Options.EnableMetadataCache = _enableMetadataCache.Value;
        Options.EnableLevelLoadBatching = _enableLevelLoadBatching.Value;
        Options.LevelLoadBudgetMs = _levelLoadBudgetMs.Value;
        Options.EnableFastLegacyCsvParser = _enableFastLegacyCsvParser.Value;

        Options.EnableInterpolationPooling = _enableInterpolationPooling.Value;
        Options.EnableFadeMaterialCaching = _enableFadeMaterialCaching.Value;
        Options.EnableDisabledParticleSuspension = _enableDisabledParticleSuspension.Value;
        Options.EnableDisabledRagdollSuspension = _enableDisabledRagdollSuspension.Value;

        Options.EnableVolumetricStateSync = _enableVolumetricStateSync.Value;
        Options.EnableInactiveVolumetricLightSuspension = _enableInactiveVolumetricLightSuspension.Value;
        Options.EnableIdleLampWatcherSuspension = _enableIdleLampWatcherSuspension.Value;
        Options.EnableLogicLightChangeDetection = _enableLogicLightChangeDetection.Value;
        Options.EnableCustomLightBudget = _enableCustomLightBudget.Value;
        Options.MaxCustomDirectLights = _maxCustomDirectLights.Value;
        Options.MaxCustomVolumetricLights = _maxCustomVolumetricLights.Value;
        Options.CustomLightShadowFaceBudget = _customLightShadowFaceBudget.Value;

        Options.EnableReflectionStateGuards = _enableReflectionStateGuards.Value;
        Options.EnableOwnedCubemapCleanup = _enableOwnedCubemapCleanup.Value;
        Options.ReflectedSkyCubemapResolution = _reflectedSkyCubemapResolution.Value;

        Options.EnableDistantWheelPhysicsLod = _enableDistantWheelPhysicsLod.Value;
        Options.WheelPhysicsLodStartDistance = _wheelPhysicsLodStartDistance.Value;
        Options.DistantWheelRaycastInterval = _distantWheelRaycastInterval.Value;
        Options.EnableRealtimeProbeThrottling = _enableRealtimeProbeThrottling.Value;
        Options.RealtimeProbeUpdatesPerSecond = _realtimeProbeUpdatesPerSecond.Value;
        Options.RealtimeProbeMovementThreshold = _realtimeProbeMovementThreshold.Value;
        Options.EnableScriptedProbeTimeSlicing = _enableScriptedProbeTimeSlicing.Value;
        Options.EnableCameraOriginRacerReflections = _enableCameraOriginRacerReflections.Value;
        Options.EnableStaticLevelMeshCombining = _enableStaticLevelMeshCombining.Value;
        Options.StaticMeshCombineChunkSize = _staticMeshCombineChunkSize.Value;
        Options.StaticMeshCombineBuildBudgetMs = _staticMeshCombineBuildBudgetMs.Value;
        Options.StaticMeshCombineMinRenderers = _staticMeshCombineMinRenderers.Value;
        Options.EnableDynamicOcclusionCulling = _enableDynamicOcclusionCulling.Value;
        Options.DynamicOcclusionDepthResolution = _dynamicOcclusionDepthResolution.Value;
        Options.DynamicOcclusionQueriesPerCamera = _dynamicOcclusionQueriesPerCamera.Value;
        Options.DynamicOcclusionQueryIntervalFrames = _dynamicOcclusionQueryIntervalFrames.Value;
        Options.DynamicOcclusionMinimumDistance = _dynamicOcclusionMinimumDistance.Value;
        Options.EnableLightLodScheduler = _enableLightLodScheduler.Value;
        Options.LightLodIntervalFrames = _lightLodIntervalFrames.Value;

        Options.LogStartupSummary = _logStartupSummary.Value;
        Options.Normalize();
    }
}
