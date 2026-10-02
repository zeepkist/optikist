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
        _configService.Changed += PerformanceRuntime.OnOptionsChanged;

        if (!PerformanceRuntime.VanillaBenchmarkMode)
        {
            _harmony = new Harmony(PluginGuid);
            PatchCoordinator.Apply(_harmony, Logger);
        }
        else Logger.LogInfo("Vanilla benchmark mode: Optikist patches and update loops remain uninstalled until restart.");
        SceneManager.sceneUnloaded += OnSceneUnloaded;

        if (_configService.Options.LogStartupSummary)
            Logger.LogInfo(PerformanceRuntime.CreateStartupSummary());
    }

    private void Update()
    {
        GameplayMeasurementRuntime.Tick();
        if (!PerformanceRuntime.VanillaBenchmarkMode) PerformanceRuntime.Tick();
    }

    private void LateUpdate()
    { if (!PerformanceRuntime.VanillaBenchmarkMode) PerformanceRuntime.LateTick(); }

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
        if (!PerformanceRuntime.VanillaBenchmarkMode) PerformanceRuntime.SceneUnloaded(scene);
    }

    private void OnDestroy()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= PerformanceRuntime.OnOptionsChanged;

        _harmony?.UnpatchSelf();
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
        VanillaBenchmarkMode = options.VanillaBenchmarkMode;
        if (VanillaBenchmarkMode) return;
        SelectedLevelRuntime.OnOptionsChanged();
        ThumbnailRuntime.OnOptionsChanged();
        ParticlePoolRuntime.OnOptionsChanged();
        MeshLodPatches.Invalidate();
        MaterialLifetimePatches.OnOptionsChanged();
        LoadingRuntime.Initialize();
        ReflectionRuntime.Initialize();
        PlanarReflectionRuntime.Initialize();
    }

    public static void Tick()
    {
        SelectedLevelRuntime.Tick();
        ThumbnailRuntime.Tick();
        FastGameLoadRuntime.Tick();
        GhostRuntime.Tick();
        ParticlePoolRuntime.Tick();
        LightingRuntime.Tick();
        ReflectionRuntime.Tick();
        HybridReflectionRuntime.TickStatus();
        PlanarReflectionRuntime.TickStatus();
        AutomaticPlanarDiscovery.Tick();
    }

    public static void LateTick()
    {
        RemoteWheelJobs.Flush();
        CustomLightBudgetRuntime.LateTick();
    }

    public static void OnOptionsChanged()
    {
        Options.Normalize();
        if (VanillaBenchmarkMode) return;
        SelectedLevelRuntime.OnOptionsChanged();
        ThumbnailRuntime.OnOptionsChanged();
        ParticlePoolRuntime.OnOptionsChanged();
        MeshLodPatches.Invalidate();
        MaterialLifetimePatches.OnOptionsChanged();
        FastGameLoadRuntime.OnOptionsChanged();
        StaticMeshCombineRuntime.OnOptionsChanged();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.OnOptionsChanged();
        GhostRuntime.OnOptionsChanged();
        CustomLightBudgetRuntime.OnOptionsChanged();
        LightingRuntime.OnOptionsChanged();
        ReflectionRuntime.OnOptionsChanged();
        HybridReflectionRuntime.Reset();
        AutomaticPlanarDiscovery.Reset();
    }

    public static void SceneUnloaded(Scene scene)
    {
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Release();
        MeshLodPatches.Invalidate();
        SelectedLevelRuntime.SceneUnloaded(scene);
        ThumbnailRuntime.SceneUnloaded(scene);
        FastGameLoadRuntime.SceneUnloaded(scene);
        StaticMeshCombineRuntime.SceneUnloaded(scene);
        ReflectionRuntime.SceneUnloaded();
        HybridReflectionRuntime.Reset();
        ReflectionVolumeApi.Clear();
        AutomaticPlanarDiscovery.Reset();
        CustomLightBudgetRuntime.SceneUnloaded();
        MaterialLifetimePatches.OnOptionsChanged();
        GhostRuntime.PruneDestroyed();
        LightingRuntime.PruneDestroyed();
    }

    public static void Shutdown()
    {
        if (VanillaBenchmarkMode) { _logger = null; return; }
        MeshLodPatches.Invalidate();
        SelectedLevelRuntime.Shutdown();
        ThumbnailRuntime.Shutdown();
        ParticlePoolRuntime.Shutdown();
        MaterialLifetimePatches.Shutdown();
        StaticMeshCombineRuntime.Shutdown();
        CustomLightBudgetRuntime.Shutdown();
        FastGameLoadRuntime.Shutdown();
        LoadingRuntime.Shutdown();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Shutdown();
        GhostRuntime.Shutdown();
        LightingRuntime.Shutdown();
        ReflectionRuntime.Shutdown();
        HybridReflectionRuntime.Reset();
        PlanarReflectionRuntime.Shutdown();
        AutomaticPlanarDiscovery.Reset();
        ReflectionVolumeApi.Clear();
        ReflectionSuppressionApi.Shutdown();
        _logger = null;
    }

    public static string CreateStartupSummary()
        => $"Performance mod v{Plugin.PluginVersion} loaded. Fast game load={OnOff(Options.EnableFastGameLoad)}; " +
           $"level loading budget={Options.LevelLoadBudgetMs} ms; " +
           $"volumetric sync={OnOff(Options.EnableVolumetricStateSync)}; " +
           $"custom lights={OnOff(Options.EnableCustomLightBudget)} " +
           $"({Options.MaxCustomDirectLights}/{Options.MaxCustomVolumetricLights}/{Options.CustomLightShadowFaceBudget}); " +
           $"realtime probe throttle={OnOff(Options.EnableRealtimeProbeThrottling)}; " +
           $"camera-following racer reflections={OnOff(Options.EnableCameraOriginRacerReflections)}; " +
           $"static mesh combining={OnOff(Options.EnableStaticLevelMeshCombining)} " +
           $"({Options.StaticMeshCombineChunkSize} m/{Options.StaticMeshCombineBuildBudgetMs} ms/" +
           $"min {Options.StaticMeshCombineMinRenderers}) (experimental).";

    private static string OnOff(bool value) => value ? "on" : "off";
}
