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
    private readonly ConfigEntry<bool> _enableLowLatencyReflections;
    private readonly ConfigEntry<float> _reflectionGpuFrameBudgetMs;
    private readonly ConfigEntry<bool> _enableScreenSpaceReflections;
    private readonly ConfigEntry<bool> _enablePlanarReflections;
    private readonly ConfigEntry<bool> _enableStaticLevelMeshCombining;
    private readonly ConfigEntry<int> _staticMeshCombineChunkSize;
    private readonly ConfigEntry<int> _staticMeshCombineMinRenderers;
    private readonly ConfigEntry<bool> _enableLightLodScheduler;
    private readonly ConfigEntry<int> _lightLodIntervalFrames;

    private readonly ConfigEntry<bool> _logStartupSummary;
    private readonly ConfigEntry<bool> _vanillaBenchmarkMode;
    private readonly ConfigEntry<bool> _enableGameplayRecording;
    private readonly ConfigEntry<int> _measurementWarmupSeconds;
    private readonly ConfigEntry<int> _measurementDurationSeconds;
    private readonly ConfigEntry<GameplayMeasurementScenario> _measurementScenario;
    private readonly ConfigEntry<string> _measurementReplayPath;
    private bool _settingsUiRegistered;

    public PerformanceConfigService(ConfigFile config)
    {
        _existingKeys = PerformanceSettingTitles.ReadKeys(config.ConfigFilePath);
        bool saveOnSet = config.SaveOnConfigSet;
        config.SaveOnConfigSet = false;
        try
        {
            _enabled = Bind(config, "General", "Enable Mod", true,
                "Turn on Optikist's improvements.");

            _enableFastGameLoad = Bind(config, "Game Launch", "Fast Game Load", true,
                "Load the game faster. Takes effect next launch.");
            _enableLevelLoadBatching = Bind(config, "Levels", "Fast Level Load", true,
                "Load levels faster.");
            _skipIntro = Bind(config, "Game Launch", "Skip Intro", true,
                "Go straight to the main menu. Requires Fast Game Load. Takes effect next launch.");

            _enableFadeMaterialCaching = Bind(config, "Remote Player Soapboxes", "Cache Materials", true,
                "Use less memory for other players' soapboxes.");
            _enableDisabledParticleSuspension = Bind(config, "Remote Player Soapboxes", "Suspend Particles", true,
                "Skip work for online particle effects when they are off in game settings.");
            _enableDisabledRagdollSuspension = Bind(config, "Remote Player Soapboxes", "Kinematic Ragdolls", true,
                "Stop ragdoll physics when online physics is off in game settings.");

            _enableVolumetricStateSync = Bind(config, "Light Updates", "Sync Settings", true,
                "Apply your graphics settings to all lights.");
            _enableInactiveVolumetricLightSuspension = Bind(config, "Light Updates", "Remove Inactive Lights", true,
                "Skip fog lighting from lights that are turned off.");
            _enableIdleLampWatcherSuspension = Bind(config, "Light Updates", "Skip Idle Checks", true,
                "Reduce work for lamps that stay the same size.");
            _enableLogicLightChangeDetection = Bind(config, "Light Updates", "Light Logic", true,
                "Skip extra updates for lights that have not changed.");
            _enableCustomLightBudget = Bind(config, "Custom Light Limits", "Limit Lights", true,
                "Limit custom lights to improve performance. No limit in Photo Mode.");
            _maxCustomDirectLights = Bind(config, "Custom Light Limits", "Max Direct Lights", 48,
                Range("Maximum custom lights shown at once.", 0, 256));
            _maxCustomVolumetricLights = Bind(config, "Custom Light Limits", "Max Volumetric Lights", 12,
                Range("Maximum custom lights that light up fog.", 0, 128));
            _customLightShadowFaceBudget = Bind(config, "Custom Light Limits", "Max Shadow Faces", 12,
                Range("Controls how many lights cast shadows. Spot lights cost 1; point lights cost 6.", 0, 384));

            _enableReflectionStateGuards = Bind(config, "Reflections", "Skip Re-render", true,
                "Skip extra reflection updates while an update is still in progress.");
            _enableOwnedCubemapCleanup = Bind(config, "Reflections", "Cleanup Cubemaps", true,
                "Free unused sky reflection images to save memory.");
            _reflectedSkyCubemapResolution = Bind(config, "Reflections", "Sky Quality", 2048,
                new ConfigDescription(
                    "Sky reflection detail. Higher values use more memory. 2048 matches vanilla Zeepkist.",
                    new AcceptableValueList<int>(256, 512, 1024, 2048)));

            _enableDistantWheelPhysicsLod = Bind(config, "Distant Wheel Suspension", "Enable", false,
                "Update distant players' wheel suspension less often.");
            _wheelPhysicsLodStartDistance = Bind(config, "Distant Wheel Suspension", "Enabled Distance", 32f,
                Range("Distance in metres before distant wheels update less often.", 5f, 500f));
            _distantWheelRaycastInterval = Bind(config, "Distant Wheel Suspension", "Update Frequency", 4,
                Range("Frames between distant wheel updates. Higher values save work but look less smooth.", 2, 30));
            _enableRealtimeProbeThrottling = Bind(config, "Reflection Updates", "Throttle Reflections", true,
                "Limit how often reflections update.");
            _realtimeProbeUpdatesPerSecond = Bind(config, "Reflection Updates", "Updates per Second", 60,
                Range("Maximum reflection updates per second.", 1, 60));
            _realtimeProbeMovementThreshold = Bind(config, "Reflection Updates", "Movement Threshold", 1f,
                Range("Movement in metres that triggers a new reflection update.", 0.05f, 100f));
            _enableScriptedProbeTimeSlicing = Bind(config, "Reflection Updates", "Spread Probe Updates", true,
                "Spread reflection updates across frames to reduce sudden slowdowns.");
            _enableCameraOriginRacerReflections = Bind(config, "Reflections", "True Reflections", true,
                "Show your racer in reflections and follow your camera. Not available in split-screen.");
            _enableLowLatencyReflections = Bind(config, "Reflection Updates", "Low Latency", false,
                "Finish captures in one frame when measured GPU frame time stays below your budget. Falls back to spread updates without valid GPU timing.");
            _reflectionGpuFrameBudgetMs = Bind(config, "Reflection Updates", "GPU Frame Budget", 8f,
                Range("Maximum measured GPU frame time in milliseconds for Low Latency. Lower values leave more GPU headroom.", 1f, 33.3f));
            _enableScreenSpaceReflections = Bind(config, "Reflections", "Screen Space Reflections", false,
                "Add reflections from visible geometry. Requires deferred rendering and supported game shaders. Cubemaps fill missing screen data. Uses more GPU time.");
            _enablePlanarReflections = Bind(config, "Reflections", "Planar Mirrors", false,
                "Render registered flat mirrors at 512 pixels and up to 30 updates per second. One mirror capture per frame. Requires reflection shader bundle. Uses more GPU time.");
            _enableStaticLevelMeshCombining = Bind(config, "Levels", "Merge Meshes", false,
                "[EXPERIMENTAL - May cause game crashes]\n\nGroup level blocks that do not move to improve performance. Takes effect next level.");
            _staticMeshCombineChunkSize = Bind(config, "Levels", "Chunk Size", 64,
                new ConfigDescription(
                    "Maximum width of grouped blocks in metres.",
                    new AcceptableValueList<int>(32, 64, 128, 256)));
            _staticMeshCombineMinRenderers = Bind(config, "Levels", "Min Blocks", 4,
                Range("Minimum number of matching blocks to group.", 2, 64));
            _enableLightLodScheduler = Bind(config, "Distant Light Updates", "Deterministic Lights", true,
                "Spread distant light checks evenly across frames.");
            _lightLodIntervalFrames = Bind(config, "Distant Light Updates", "Update Frequency", 4,
                Range("Frames between distant light checks.", 2, 16));

            _logStartupSummary = Bind(config, "Diagnostics", "Startup Summary", false,
                "Write active settings to the game log at startup.");
            _vanillaBenchmarkMode = Bind(config, "Diagnostics", "Vanilla Benchmark", false,
                "Keep all Optikist patches uninstalled for baseline recording. Takes effect next launch. Recorder remains available.");
            _enableGameplayRecording = Bind(config, "Diagnostics", "Record Gameplay", false,
                "Press F8 to capture gameplay metrics after warmup. Press again to stop. Set Replay File first. Saves CSV and session metadata in BepInEx/OptikistMeasurements.");
            _measurementWarmupSeconds = Bind(config, "Diagnostics", "Warmup Seconds", 10,
                Range("Seconds before metrics start recording.", 1, 60));
            _measurementDurationSeconds = Bind(config, "Diagnostics", "Capture Seconds", 60,
                Range("Seconds of gameplay to measure. Stops after 60000 frames if reached first.", 10, 300));
            _measurementScenario = Bind(config, "Diagnostics", "Scenario", GameplayMeasurementScenario.LargeTrack,
                "Scenario label for matched baseline and Optikist recordings.");
            _measurementReplayPath = Bind(config, "Diagnostics", "Replay File", "",
                "Full path to the exact replay used by both runs. Recorder hashes this file. Start the same replay and camera segment before pressing F8.");

            _enableFanScratch = Bind(config, "Physics", "Reuse Fan Scratch", true,
                "Reduce extra work from fans without changing their force.");

            _enableReceivedLevelBuilder = Bind(config, "Online Loading", "Efficient Packet Assembly", true,
                "Reduce work when receiving online levels.");

            _enableMaterialLifetime = Bind(config, "Materials", "Manage Material Lifetimes", true,
                "Save memory used by particle effects and checkpoint glows.");

            _enableMeshLodOptimization = Bind(config, "Mesh LOD", "Optimize Mesh LOD", true,
                "Spread checks for block detail and shadows across frames.");

            _enableLightSelectionOptimization = Bind(config, "Custom Light Limits", "Efficient Light Selection", true,
                "Reduce work when choosing which custom lights to show.");

            _enableParticlePoolOptimization = Bind(config, "Particles", "Optimize Particle Pools", true,
                "Prepare particle effects gradually and reuse them to reduce slowdowns.");

            _enableThumbnailOptimization = Bind(config, "Thumbnails", "Optimize Thumbnail Browsing", true,
                "Reuse level previews and load them in the background for smoother browsing.");

            _enableSelectedLevelPreparation = Bind(config, "Levels", "Prepare Levels Asynchronously", true,
                "Prepare selected levels in the background to keep the game responsive.");

            _remoteWheelJobs = Bind(config, "Ghosts", "Batch Remote Wheel Raycasts", true,
                "Use extra CPU cores for other players' wheel updates.");

            _numericalJobs = Bind(config, "General", "Parallel LOD And Lights", true,
                "Use extra CPU cores for block detail and lighting.");

            _threadedMeshPreparation = Bind(config, "Mesh Combining", "Prepare Mesh Combines On Workers", true,
                "Prepare block groups in the background. Requires Merge Meshes.");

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
                .Entry(_numericalJobs, "LOD And Lights")
                .Drawer(new ZeepSettingsHeaderDrawer("Diagnostics"))
                .Entry(_logStartupSummary, "Startup Summary")
                .Entry(_vanillaBenchmarkMode, "Vanilla Benchmark")
                .Entry(_enableGameplayRecording, "Record Gameplay")
                .Entry(_measurementWarmupSeconds, "Warmup Seconds")
                .Entry(_measurementDurationSeconds, "Capture Seconds")
                .Entry(_measurementScenario, "Scenario")
                .Entry(_measurementReplayPath, "Replay File");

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
                .Entry(_staticMeshCombineMinRenderers, "Min Blocks");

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
                .Entry(_enableScreenSpaceReflections, "Screen Reflections")
                .Entry(_enablePlanarReflections, "Planar Mirrors")
                .Drawer(new ReflectionStatusDrawer())
                .Drawer(new ZeepSettingsHeaderDrawer("Reflection Updates"))
                .Entry(_enableRealtimeProbeThrottling, "Throttle Reflections")
                .Entry(_realtimeProbeUpdatesPerSecond, "Updates per Second")
                .Entry(_realtimeProbeMovementThreshold, "Movement Threshold")
                .Entry(_enableScriptedProbeTimeSlicing, "Spread Probe Updates")
                .Entry(_enableLowLatencyReflections, "Low Latency")
                .Entry(_reflectionGpuFrameBudgetMs, "GPU Frame Budget");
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
        Options.EnableLowLatencyReflections = _enableLowLatencyReflections.Value;
        Options.ReflectionGpuFrameBudgetMs = _reflectionGpuFrameBudgetMs.Value;
        Options.EnableScreenSpaceReflections = _enableScreenSpaceReflections.Value;
        Options.EnablePlanarReflections = _enablePlanarReflections.Value;
        Options.EnableStaticLevelMeshCombining = _enableStaticLevelMeshCombining.Value;
        Options.StaticMeshCombineChunkSize = _staticMeshCombineChunkSize.Value;
        Options.StaticMeshCombineBuildBudgetMs = PerformanceOptions.InternalMeshBuildBudgetMs;
        Options.StaticMeshCombineMinRenderers = _staticMeshCombineMinRenderers.Value;
        Options.EnableLightLodScheduler = _enableLightLodScheduler.Value;
        Options.LightLodIntervalFrames = _lightLodIntervalFrames.Value;

        Options.LogStartupSummary = _logStartupSummary.Value;
        Options.VanillaBenchmarkMode = _vanillaBenchmarkMode.Value;
        Options.EnableGameplayRecording = _enableGameplayRecording.Value;
        Options.MeasurementWarmupSeconds = _measurementWarmupSeconds.Value;
        Options.MeasurementDurationSeconds = _measurementDurationSeconds.Value;
        Options.MeasurementScenario = _measurementScenario.Value;
        Options.MeasurementReplayPath = _measurementReplayPath.Value;
        Options.Normalize();
    }
}
