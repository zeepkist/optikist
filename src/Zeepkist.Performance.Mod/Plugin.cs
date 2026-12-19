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
            GameplayMeasurementRuntime.Stop("mod disabled");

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

        PerformanceRuntime.StartOptimizations();
        _harmony = new Harmony(PluginGuid);
        PatchCoordinator.Apply(_harmony, Logger);
    }

    private void StopOptimizations()
    {
        if (_harmony == null) return;
        BootLoadingPatch.Restore();
        _harmony.UnpatchSelf();
        _harmony = null;
        PerformanceRuntime.StopOptimizations();
    }

    private void Update()
    {
        if (!PerformanceRuntime.Options.Enabled) return;
        GameplayMeasurementRuntime.Tick();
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
        VanillaBenchmarkMode = options.Enabled && options.VanillaBenchmarkMode;
    }

    public static void StartOptimizations()
    {
        ThumbnailRuntime.OnOptionsChanged();
        ParticlePoolRuntime.OnOptionsChanged();
        MeshLodPatches.Invalidate();
        MaterialLifetimePatches.OnOptionsChanged();
        ReflectionRuntime.Initialize();
    }

    public static void Tick()
    {
        ThumbnailRuntime.Tick();
        GhostRuntime.Tick();
        ParticlePoolRuntime.Tick();
        LightingRuntime.Tick();
        ReflectionRuntime.Tick();
    }

    public static void LateTick()
    {
        RemoteWheelJobs.Flush();
        CustomLightBudgetRuntime.LateTick();
    }

    public static void OnOptionsChanged()
    {
        Options.Normalize();
        ThumbnailRuntime.OnOptionsChanged();
        ParticlePoolRuntime.OnOptionsChanged();
        MeshLodPatches.Invalidate();
        MaterialLifetimePatches.OnOptionsChanged();
        StaticMeshCombineRuntime.OnOptionsChanged();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.OnOptionsChanged();
        GhostRuntime.OnOptionsChanged();
        CustomLightBudgetRuntime.OnOptionsChanged();
        LightingRuntime.OnOptionsChanged();
        ReflectionRuntime.OnOptionsChanged();
    }

    public static void SceneUnloaded(Scene scene)
    {
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Release();
        MeshLodPatches.Invalidate();
        ThumbnailRuntime.SceneUnloaded(scene);
        StaticMeshCombineRuntime.SceneUnloaded(scene);
        ReflectionRuntime.SceneUnloaded();
        ReflectionVolumeApi.Clear();
        CustomLightBudgetRuntime.SceneUnloaded();
        MaterialLifetimePatches.OnOptionsChanged();
        GhostRuntime.PruneDestroyed();
        LightingRuntime.PruneDestroyed();
    }

    public static void StopOptimizations()
    {
        MeshLodPatches.Invalidate();
        ThumbnailRuntime.Shutdown();
        ParticlePoolRuntime.Shutdown();
        MaterialLifetimePatches.OnOptionsChanged();
        StaticMeshCombineRuntime.Shutdown();
        CustomLightBudgetRuntime.Shutdown();
        NumericalJobs.ReleaseAll();
        RemoteWheelJobs.Shutdown();
        GhostRuntime.Shutdown();
        LightingRuntime.Shutdown();
        ReflectionRuntime.Shutdown();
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
           $"camera-following racer reflections={OnOff(Options.EnableCameraOriginRacerReflections)}; " +
           $"static mesh combining={OnOff(Options.EnableStaticLevelMeshCombining)} " +
           $"({Options.StaticMeshCombineChunkSize} m/{Options.StaticMeshCombineBuildBudgetMs} ms/" +
           $"min {Options.StaticMeshCombineMinRenderers}) (experimental).";

    private static string OnOff(bool value) => value ? "on" : "off";
}
