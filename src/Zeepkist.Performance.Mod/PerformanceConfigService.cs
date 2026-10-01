using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using ZeepSDK.Settings;
using ZeepSDK.Settings.Drawers;

namespace ZeepCentraal.Optikist;

internal sealed class PerformanceConfigService : IDisposable
{

    private readonly HashSet<string> _existingKeys;
    private readonly List<Action> _unsubscribeActions = new List<Action>();

    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<bool> _threadedMeshPreparation;
    private readonly ConfigEntry<bool> _numericalJobs;
    private readonly ConfigEntry<bool> _remoteWheelJobs;
    private readonly ConfigEntry<bool> _enableSelectedLevelPreparation;
    private readonly ConfigEntry<bool> _enableThumbnailOptimization;
    private readonly ConfigEntry<bool> _enableParticlePoolOptimization;
    private readonly ConfigEntry<bool> _enableLightSelectionOptimization;
    private readonly ConfigEntry<bool> _enableMeshLodOptimization;
    private readonly ConfigEntry<bool> _enableMaterialLifetime;
    private readonly ConfigEntry<bool> _enableReceivedLevelBuilder;
    private readonly ConfigEntry<bool> _enableFanScratch;

    private readonly ConfigEntry<bool> _enableFastGameLoad;
    private readonly ConfigEntry<bool> _skipIntro;
    private readonly ConfigEntry<bool> _enableLevelLoadBatching;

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
        _existingKeys = PerformanceSettingTitles.ReadKeys(config.ConfigFilePath);
        bool saveOnSet = config.SaveOnConfigSet;
        config.SaveOnConfigSet = false;
        try
        {
            _enabled = Bind(config, "General", "Enable Mod", true,
                "Enable all optimisations.");

            _enableFastGameLoad = Bind(config, "Game Launch", "Fast Game Load", true,
                "Speed up game launch time.\nChanges apply next launch.");
            _enableLevelLoadBatching = Bind(config, "Levels", "Fast Level Load", true,
                "Speed up level load time.");
            _skipIntro = Bind(config, "Game Launch", "Skip Intro", true,
                "Go straight to Main Menu once loaded.\nRequires Fast Game Load; applies next launch.");

            _enableFadeMaterialCaching = Bind(config, "Remote Player Soapboxes", "Cache Materials", true,
                "Cache soapbox materials for close players.");
            _enableDisabledParticleSuspension = Bind(config, "Remote Player Soapboxes", "Suspend Particles", true,
                "Optimise online particles when particles\nare disabled in vanilla settings.");
            _enableDisabledRagdollSuspension = Bind(config, "Remote Player Soapboxes", "Kinematic Ragdolls", true,
                "Also disable ragdoll physics calculations\nwhen vanilla online physics is disabled.");

            _enableVolumetricStateSync = Bind(config, "Light Updates", "Sync Settings", true,
                "Apply graphics settings consistently\nto all light types.");
            _enableInactiveVolumetricLightSuspension = Bind(config, "Light Updates", "Remove Inactive Lights", true,
                "Exclude inactive lights from\nvolumetric rendering.");
            _enableIdleLampWatcherSuspension = Bind(config, "Light Updates", "Skip Idle Checks", true,
                "Skip scale checks on lamps\nthat do not change size.");
            _enableLogicLightChangeDetection = Bind(config, "Light Updates", "Light Logic", true,
                "Skip writing unchanged logic light values.");
            _enableCustomLightBudget = Bind(config, "Custom Light Limits", "Limit Lights", true,
                "Limit custom point and spot light rendering.\nBypassed in Photo Mode.");
            _maxCustomDirectLights = Bind(config, "Custom Light Limits", "Max Direct Lights", 48,
                Range("Max custom lights rendered.", 0, 256));
            _maxCustomVolumetricLights = Bind(config, "Custom Light Limits", "Max Volumetric Lights", 12,
                Range("Max custom lights with volumetric rendering.", 0, 128));
            _customLightShadowFaceBudget = Bind(config, "Custom Light Limits", "Max Shadow Faces", 12,
                Range("Spot lights cost 1 face; point lights cost 6.", 0, 384));

            _enableReflectionStateGuards = Bind(config, "Reflections", "Skip Re-render", true,
                "Skip duplicate updates and render requests\nwhile the previous capture is unfinished.");
            _enableOwnedCubemapCleanup = Bind(config, "Reflections", "Cleanup Cubemaps", true,
                "Destroy owned sky cubemaps after unloading.");
            _reflectedSkyCubemapResolution = Bind(config, "Reflections", "Sky Quality", 2048,
                new ConfigDescription(
                    "Cubemap resolution. 2048 preserves vanilla quality.",
                    new AcceptableValueList<int>(256, 512, 1024, 2048)));

            _enableDistantWheelPhysicsLod = Bind(config, "Distant Wheel Suspension", "Enable", false,
                "Throttle suspension raycasts for distant\nremote player wheels.");
            _wheelPhysicsLodStartDistance = Bind(config, "Distant Wheel Suspension", "Enabled Distance", 32f,
                Range("Distance where wheel suspension updates\nare throttled (metres).", 5f, 500f));
            _distantWheelRaycastInterval = Bind(config, "Distant Wheel Suspension", "Update Frequency", 4,
                Range("Frames between suspension raycasts.", 2, 30));
            _enableRealtimeProbeThrottling = Bind(config, "Reflection Updates", "Throttle Reflections", true,
                "Switch realtime probe to script-driven updates.");
            _realtimeProbeUpdatesPerSecond = Bind(config, "Reflection Updates", "Updates per Second", 60,
                Range("Maximum scripted realtime reflection updates per second.", 1, 60));
            _realtimeProbeMovementThreshold = Bind(config, "Reflection Updates", "Movement Threshold", 1f,
                Range("Movement that requests an immediate probe render.", 0.05f, 100f));
            _enableScriptedProbeTimeSlicing = Bind(config, "Reflection Updates", "Spread Probe Updates", true,
                "Render one cubemap face per frame for scripted probes.");
            _enableCameraOriginRacerReflections = Bind(config, "Reflections", "True Reflections", true,
                "Use camera position for reflection probe origin.\nIncludes the active racer; no split-screen.");
            _enableStaticLevelMeshCombining = Bind(config, "Levels", "Merge Meshes", false,
                "[EXPERIMENTAL - May cause game crashes]\nCombine compatible static block meshes\nwith matching materials. Applies next level.");
            _staticMeshCombineChunkSize = Bind(config, "Levels", "Chunk Size", 64,
                new ConfigDescription(
                    "Max horizontal size of merged mesh chunks (metres).",
                    new AcceptableValueList<int>(32, 64, 128, 256)));
            _staticMeshCombineMinRenderers = Bind(config, "Levels", "Min Blocks", 4,
                Range("Minimum compatible block meshes to merge.", 2, 64));
            _enableDynamicOcclusionCulling = Bind(config, "Dynamic Occlusion", "Dynamic Occlusion", false,
                "[EXPERIMENTAL - May cause game crashes]\nCull opaque meshes hidden from every player camera.");
            _dynamicOcclusionDepthResolution = Bind(config, "Dynamic Occlusion", "Depth Buffer", 512,
                new ConfigDescription(
                    "Hi-Z depth-buffer resolution. Higher values improve\nprecision with increased GPU load.",
                    new AcceptableValueList<int>(256, 512, 1024)));
            _dynamicOcclusionQueriesPerCamera = Bind(config, "Dynamic Occlusion", "Meshes per Update", 2048,
                Range("Max meshes checked per camera update.\nHigher values cost more GPU time.", 128, 8192));
            _dynamicOcclusionQueryIntervalFrames = Bind(config, "Dynamic Occlusion", "Update Frequency", 2,
                Range("Frames between GPU occlusion queries.", 1, 8));
            _dynamicOcclusionMinimumDistance = Bind(config, "Dynamic Occlusion", "Min Distance", 15f,
                Range("Blocks closer than this distance are never\nocclusion-suppressed (metres).", 0f, 100f));
            _enableLightLodScheduler = Bind(config, "Distant Light Updates", "Deterministic Lights", true,
                "Replace random far-light polling with fixed phases.");
            _lightLodIntervalFrames = Bind(config, "Distant Light Updates", "Update Frequency", 4,
                Range("Frames between far-light distance checks.", 2, 16));

            _logStartupSummary = Bind(config, "Diagnostics", "Startup Summary", false,
                "Log enabled modules and normalized budgets at startup.");

            _enableFanScratch = Bind(config, "Physics", "Reuse Fan Scratch", true,
                "Reuse fan collider bookkeeping without changing forces.");

            _enableReceivedLevelBuilder = Bind(config, "Online Loading", "Efficient Packet Assembly", true,
                "Avoid repeated copying while assembling received level data.");

            _enableMaterialLifetime = Bind(config, "Materials", "Manage Material Lifetimes", true,
                "Reuse particle materials and clean up owned particle and checkpoint clones.");

            _enableMeshLodOptimization = Bind(config, "Mesh LOD", "Optimize Mesh LOD", true,
                "Spread steady-state mesh LOD work and reuse unchanged shadow decisions.");

            _enableLightSelectionOptimization = Bind(config, "Custom Light Limits", "Efficient Light Selection", true,
                "Reduce light selection work while preserving budgets and ranking.");

            _enableParticlePoolOptimization = Bind(config, "Particles", "Optimize Particle Pools", true,
                "Use FIFO free lists and a shared pool warmup budget.");

            _enableThumbnailOptimization = Bind(config, "Thumbnails", "Optimize Thumbnail Browsing", true,
                "Reuse the native thumbnail cache and load browser thumbnails asynchronously.");

            _enableSelectedLevelPreparation = Bind(config, "Levels", "Prepare Levels Asynchronously", true,
                "Prepare selected level files and JSON on bounded workers.");

            _remoteWheelJobs = Bind(config, "Ghosts", "Batch Remote Wheel Raycasts", true,
                "Batch remote-wheel physics queries with Unity jobs; retain synchronous queries below 32 due rays.");

            _numericalJobs = Bind(config, "General", "Parallel LOD Light And Occlusion", true,
                "Evaluate numerical LOD, light influence and occlusion relevance using Unity jobs at 128 candidates; snapshots and engine changes stay on the main thread.");

            _threadedMeshPreparation = Bind(config, "Mesh Combining", "Prepare Mesh Combines On Workers", true,
                "Prepare deterministic static-mesh groups, partitions and transforms on bounded workers when static mesh combining is enabled.");

            RefreshOptions();
        }
        finally
        {
            config.SaveOnConfigSet = saveOnSet;
        }
        if (saveOnSet) config.Save();
    }

    public void RegisterSettingsUi(Plugin plugin)
    {
        if (_settingsUiRegistered)
            return;

        SettingsApi.ConfigureModSettingsTabs(plugin, builder =>
        {
            builder.Tab("General")
                .Drawer(new ZeepSettingsHeaderDrawer("Mod"))
                .Entry(_enabled, "Enable Mod")
                .Drawer(new ZeepSettingsHeaderDrawer("Game Launch"))
                .Entry(_enableFastGameLoad, "Fast Game Load")
                .Entry(_skipIntro, "Skip Intro")
                .Drawer(new ZeepSettingsHeaderDrawer("Physics"))
                .Entry(_enableFanScratch, "Reuse Fan Scratch")
                .Drawer(new ZeepSettingsHeaderDrawer("Materials"))
                .Entry(_enableMaterialLifetime, "Material Lifetimes")
                .Drawer(new ZeepSettingsHeaderDrawer("Particles"))
                .Entry(_enableParticlePoolOptimization, "Fast Particle Pools")
                .Drawer(new ZeepSettingsHeaderDrawer("Parallel Calculations"))
                .Entry(_numericalJobs, "LOD Lights Occlusion")
                .Drawer(new ZeepSettingsHeaderDrawer("Diagnostics"))
                .Entry(_logStartupSummary, "Startup Summary");

            builder.Tab("Levels")
                .Drawer(new ZeepSettingsHeaderDrawer("Loading"))
                .Entry(_enableLevelLoadBatching, "Fast Level Load")
                .Entry(_enableSelectedLevelPreparation, "Prepare Level Data")
                .Drawer(new ZeepSettingsHeaderDrawer("Browsing"))
                .Entry(_enableThumbnailOptimization, "Async Thumbnails")
                .Drawer(new ZeepSettingsHeaderDrawer("Mesh LOD"))
                .Entry(_enableMeshLodOptimization, "Optimize Mesh LOD")
                .Drawer(new ZeepSettingsHeaderDrawer("Mesh Combining"))
                .Entry(_enableStaticLevelMeshCombining, "Merge Meshes")
                .Entry(_threadedMeshPreparation, "Worker Mesh Combining")
                .Entry(_staticMeshCombineChunkSize, "Chunk Size")
                .Entry(_staticMeshCombineMinRenderers, "Min Blocks")
                .Drawer(new ZeepSettingsHeaderDrawer("Dynamic Occlusion"))
                .Entry(_enableDynamicOcclusionCulling, "Dynamic Occlusion")
                .Entry(_dynamicOcclusionDepthResolution, "Depth Buffer")
                .Entry(_dynamicOcclusionQueriesPerCamera, "Meshes per Update")
                .Entry(_dynamicOcclusionQueryIntervalFrames, "Update Frequency")
                .Entry(_dynamicOcclusionMinimumDistance, "Min Distance");

            builder.Tab("Online")
                .Drawer(new ZeepSettingsHeaderDrawer("Level Transfer"))
                .Entry(_enableReceivedLevelBuilder, "Fast Packet Assembly")
                .Drawer(new ZeepSettingsHeaderDrawer("Remote Soapboxes"))
                .Entry(_enableFadeMaterialCaching, "Cache Materials")
                .Entry(_enableDisabledParticleSuspension, "Suspend Particles")
                .Entry(_enableDisabledRagdollSuspension, "Kinematic Ragdolls")
                .Drawer(new ZeepSettingsHeaderDrawer("Wheel Suspension"))
                .Entry(_remoteWheelJobs, "Batch Wheel Raycasts")
                .Entry(_enableDistantWheelPhysicsLod, "Distant Wheel LOD")
                .Drawer(new PerformancePresetDrawer<float>(_wheelPhysicsLodStartDistance, "Enabled Distance",
                    PerformanceSettingPresets.WheelDistances, PerformanceSettingPresets.WheelDistanceLabels))
                .Drawer(new PerformancePresetDrawer<int>(_distantWheelRaycastInterval, "Update Frequency",
                    PerformanceSettingPresets.WheelIntervals, PerformanceSettingPresets.WheelIntervalLabels));

            builder.Tab("Lights")
                .Drawer(new ZeepSettingsHeaderDrawer("Light Updates"))
                .Entry(_enableVolumetricStateSync, "Sync Settings")
                .Entry(_enableInactiveVolumetricLightSuspension, "Remove Inactive Lights")
                .Entry(_enableIdleLampWatcherSuspension, "Skip Idle Checks")
                .Entry(_enableLogicLightChangeDetection, "Light Logic")
                .Drawer(new ZeepSettingsHeaderDrawer("Custom Light Limits"))
                .Entry(_enableCustomLightBudget, "Limit Lights")
                .Entry(_enableLightSelectionOptimization, "Fast Light Selection")
                .Entry(_maxCustomDirectLights, "Max Direct Lights")
                .Entry(_maxCustomVolumetricLights, "Max Volumetric Lights")
                .Drawer(new PerformancePresetDrawer<int>(_customLightShadowFaceBudget, "Max Shadow Faces",
                    PerformanceSettingPresets.ShadowFaces, PerformanceSettingPresets.ShadowFaceLabels))
                .Drawer(new ZeepSettingsHeaderDrawer("Distant Light Updates"))
                .Entry(_enableLightLodScheduler, "Deterministic Lights")
                .Entry(_lightLodIntervalFrames, "Update Frequency");

            builder.Tab("Reflections")
                .Drawer(new ZeepSettingsHeaderDrawer("Sky Reflections"))
                .Entry(_enableReflectionStateGuards, "Skip Re-render")
                .Entry(_enableOwnedCubemapCleanup, "Cleanup Cubemaps")
                .Entry(_reflectedSkyCubemapResolution, "Sky Quality")
                .Entry(_enableCameraOriginRacerReflections, "Accurate Reflections")
                .Drawer(new ZeepSettingsHeaderDrawer("Reflection Updates"))
                .Entry(_enableRealtimeProbeThrottling, "Throttle Reflections")
                .Entry(_realtimeProbeUpdatesPerSecond, "Updates per Second")
                .Entry(_realtimeProbeMovementThreshold, "Movement Threshold")
                .Entry(_enableScriptedProbeTimeSlicing, "Spread Probe Updates");
        });
        // Entry-level layouts do not mark legacy storage sections as assigned in ZeepSDK.
        // Only show the configured tabs, not a second copy of those sections underneath.
        SettingsApi.RegisterModSettingsDrawers(plugin,
            context => context.CreateDefaultDrawers().OfType<ZeepSettingsTabbedSectionsDrawer>());
        _settingsUiRegistered = true;
    }

    public void ClearSettingsUi()
    {
        SettingsApi.ClearModSettingsTabs(Plugin.PluginGuid);
        SettingsApi.RegisterModSettingsDrawers(Plugin.PluginGuid, context => context.CreateDefaultDrawers());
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
        // Wrap once for SDK entries, preset drawers and persisted config comments.
        // Keep acceptable values and metadata intact.
        description = new ConfigDescription(PerformanceSettingsText.WrapTooltip(description.Description),
            description.AcceptableValues, description.Tags);
        T previousValue = defaultValue;
        bool migrate = false;
        string? legacySection, legacyKey;
        if (PerformanceSettingTitles.TryGetLegacy(section, key, out legacySection, out legacyKey) &&
            _existingKeys.Contains(PerformanceSettingTitles.Key(legacySection!, legacyKey!)))
        {
            ConfigEntry<T> legacy = config.Bind(legacySection!, legacyKey!, defaultValue, description);
            previousValue = legacy.Value;
            config.Remove(legacy.Definition);
            migrate = !_existingKeys.Contains(PerformanceSettingTitles.Key(section, key));
        }
        ConfigEntry<T> entry = config.Bind(section, key, defaultValue, description);
        if (migrate) entry.Value = previousValue;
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
        Options.EnableThreadedMeshPreparation = _threadedMeshPreparation.Value;
        Options.EnableNumericalJobs = _numericalJobs.Value;
        Options.EnableRemoteWheelJobs = _remoteWheelJobs.Value;
        Options.EnableSelectedLevelPreparation = _enableSelectedLevelPreparation.Value;
        Options.EnableThumbnailOptimization = _enableThumbnailOptimization.Value;
        Options.EnableParticlePoolOptimization = _enableParticlePoolOptimization.Value;
        Options.EnableLightSelectionOptimization = _enableLightSelectionOptimization.Value;
        Options.EnableMeshLodOptimization = _enableMeshLodOptimization.Value;
        Options.EnableMaterialLifetime = _enableMaterialLifetime.Value;
        Options.EnableReceivedLevelBuilder = _enableReceivedLevelBuilder.Value;
        Options.EnableFanScratch = _enableFanScratch.Value;

        Options.EnableFastGameLoad = _enableFastGameLoad.Value;
        Options.SkipIntro = _skipIntro.Value;
        Options.EnableLevelLoadBatching = _enableLevelLoadBatching.Value;
        Options.LevelLoadBudgetMs = PerformanceOptions.InternalLevelLoadBudgetMs;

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
        Options.StaticMeshCombineBuildBudgetMs = PerformanceOptions.InternalMeshBuildBudgetMs;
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
