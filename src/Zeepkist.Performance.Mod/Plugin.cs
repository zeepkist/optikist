using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.7.5")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.optikist";
    public const string PluginName = "Optikist";
    public const string PluginVersion = PluginBuildInfo.Version;

    private Harmony? _harmony;
    private PerformanceConfigService? _configService;

    private void Awake()
    {
        _configService = new PerformanceConfigService(Config);
        PerformanceRuntime.Initialize(Logger, _configService.Options);
        _configService.Changed += OnOptionsChanged;
        OnOptionsChanged();
        if (PerformanceRuntime.VanillaBenchmarkMode) Logger.LogInfo("Vanilla benchmark mode: Optikist patches and update loops remain uninstalled until restart.");
        SceneManager.sceneUnloaded += OnSceneUnloaded;

        if (_configService.Options.Enabled && _configService.Options.LogStartupSummary)
            Logger.LogInfo(PerformanceRuntime.CreateStartupSummary());
    }

    private void OnOptionsChanged()
    {
        if (!PerformanceRuntime.Options.Enabled)
        {
            GameplayMeasurementRuntime.Stop("mod disabled");
        }

        if (!PerformanceRuntime.Active)
        {
            StopOptimizations();
            return;
        }

        if (_harmony != null)
        {
            PerformanceRuntime.OnOptionsChanged();
            return;
        }

        FeatureAvailability.Reset();
        _harmony = new Harmony(PluginGuid);
        PatchCoordinator.Apply(_harmony, Logger);
        PerformanceRuntime.StartOptimizations();
    }

    private void StopOptimizations()
    {
        if (_harmony == null) return;
        BootLoadingPatch.Restore();
        _harmony.UnpatchSelf();
        _harmony = null;
        PerformanceRuntime.StopOptimizations();
        FeatureAvailability.Reset();
    }

    private void Update()
    {
        if (!PerformanceRuntime.Options.Enabled) return;
        if (FeatureAvailability.Available(Feature.Recording)) GameplayMeasurementRuntime.Tick();
        if (PerformanceRuntime.Active) PerformanceRuntime.Tick();
    }

    private void LateUpdate()
    { if (PerformanceRuntime.Active) PerformanceRuntime.LateTick(); }

    private void Start()
    {
        if (_configService == null)
            return;

        try
        {
            _configService.RegisterSettingsUi(this);
            Logger.LogInfo("Performance settings tabs registered with ZeepSDK.");
        }
        catch (Exception exception)
        {
            Logger.LogWarning(
                $"Performance settings tabs could not be registered; runtime remains active: {exception.Message}");
        }
    }

    private static void OnSceneUnloaded(Scene scene)
    {
        GameplayMeasurementRuntime.Stop("scene unloaded");
        ReflectionVolumeApi.Clear();
        if (PerformanceRuntime.Active) PerformanceRuntime.SceneUnloaded(scene);
    }

    private void OnDestroy()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= OnOptionsChanged;

        StopOptimizations();
        GameplayMeasurementRuntime.Shutdown();
        PerformanceRuntime.Shutdown();
        try
        {
            _configService?.ClearSettingsUi();
        }
        catch (Exception exception)
        {
            Logger.LogWarning($"Performance settings tabs could not be cleared: {exception.Message}");
        }
        _configService?.Dispose();
    }
}

internal static class PerformanceRuntime
{
    private static ManualLogSource? _logger;

    public static PerformanceOptions Options { get; private set; } = new PerformanceOptions();
    public static ManualLogSource Logger => _logger ?? throw new InvalidOperationException("Runtime is not initialized.");
    public static bool VanillaBenchmarkMode { get; private set; }
    public static bool Active => Options.Enabled && !VanillaBenchmarkMode;

    public static void Initialize(ManualLogSource logger, PerformanceOptions options)
    {
        _logger = logger;
        Options = options;
        Options.Normalize();
        AdaptiveRuntime.Quality.Reset();
        VanillaBenchmarkMode = options.Enabled && options.VanillaBenchmarkMode;
        if (VanillaBenchmarkMode) CheckRecording();
    }

    internal static void CheckRecording()
        => FeatureAvailability.Validate(Feature.Recording, GameplayMeasurementRuntime.Prepare, Logger.LogWarning);

    public static void StartOptimizations()
    {
        if (FeatureAvailability.Available(Feature.Thumbnails)) ThumbnailRuntime.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.ParticlePool)) ParticlePoolRuntime.Configure(true);
        if (FeatureAvailability.Available(Feature.MeshLod)) MeshLodPatches.Invalidate();
        if (FeatureAvailability.Available(Feature.Reflections)) ReflectionRuntime.Initialize();
    }

    public static void Tick()
    {
        AdaptiveRuntime.Tick();
        if (FeatureAvailability.Available(Feature.Thumbnails)) ThumbnailRuntime.Tick();
        if (FeatureAvailability.Available(Feature.ParticlePool)) ParticlePoolRuntime.Tick();
        LightingRuntime.Tick();
        if (FeatureAvailability.Available(Feature.Reflections)) ReflectionRuntime.Tick();
    }

    public static void LateTick()
    {
        RemoteWheelJobs.Flush();
        if (FeatureAvailability.Available(Feature.LightLimits)) CustomLightBudgetRuntime.LateTick();
    }

    public static void OnOptionsChanged()
    {
        Options.Normalize();
        AdaptiveRuntime.Quality.Reset();
        if (FeatureAvailability.Available(Feature.Thumbnails)) ThumbnailRuntime.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.ParticlePool)) ParticlePoolRuntime.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.MeshLod)) MeshLodPatches.Invalidate();
        MaterialLifetimePatches.OnOptionsChanged();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.OnOptionsChanged();
        GhostRuntime.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.LightLimits)) CustomLightBudgetRuntime.OnOptionsChanged();
        LightingRuntime.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.Reflections)) ReflectionRuntime.OnOptionsChanged();
    }

    public static void SceneUnloaded(Scene scene)
    {
        AdaptiveRuntime.Quality.Reset();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Release();
        if (FeatureAvailability.Available(Feature.MeshLod)) MeshLodPatches.Invalidate();
        if (FeatureAvailability.Available(Feature.Thumbnails)) ThumbnailRuntime.SceneUnloaded(scene);
        if (FeatureAvailability.Available(Feature.Reflections)) ReflectionRuntime.SceneUnloaded();
        if (FeatureAvailability.Available(Feature.LightLimits)) CustomLightBudgetRuntime.SceneUnloaded();
        MaterialLifetimePatches.OnOptionsChanged();
        GhostRuntime.PruneDestroyed();
        LightingRuntime.PruneDestroyed();
    }

    public static void StopOptimizations()
    {
        AdaptiveRuntime.Quality.Reset();
        if (FeatureAvailability.Available(Feature.MeshLod)) MeshLodPatches.Invalidate();
        if (FeatureAvailability.Available(Feature.Thumbnails)) ThumbnailRuntime.Shutdown();
        if (FeatureAvailability.Available(Feature.ParticlePool)) ParticlePoolRuntime.Shutdown();
        MaterialLifetimePatches.OnOptionsChanged();
        if (FeatureAvailability.Available(Feature.LightLimits)) CustomLightBudgetRuntime.Shutdown();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Shutdown();
        GhostRuntime.Shutdown();
        LightingRuntime.Shutdown();
        if (FeatureAvailability.Available(Feature.Reflections)) ReflectionRuntime.Shutdown();
    }

    public static void Shutdown()
    {
        MaterialLifetimePatches.Shutdown();
        ReflectionVolumeApi.Clear();
        ReflectionSuppressionApi.Shutdown();
        _logger = null;
    }

    public static string CreateStartupSummary()
        => $"Performance mod v{Plugin.PluginVersion} loaded. skip intro={OnOff(Options.SkipIntro)}; " +
           $"volumetric sync={OnOff(Options.EnableVolumetricStateSync)}; " +
           $"custom lights={OnOff(Options.EnableCustomLightBudget)} " +
           $"({Options.MaxCustomDirectLights}/{Options.MaxCustomVolumetricLights}/{Options.CustomLightShadowFaceBudget}); " +
           $"realtime probe throttle={OnOff(Options.EnableRealtimeProbeThrottling)}; " +
           $"camera-following racer reflections={OnOff(Options.EnableCameraOriginRacerReflections)}.";

    private static string OnOff(bool value) => value ? "on" : "off";
}
