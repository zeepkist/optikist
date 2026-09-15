using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.6.1")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.optikist";
    public const string PluginName = "Optikist";
    public const string PluginVersion = "1.6.0";

    private Harmony? _harmony;
    private PerformanceConfigService? _configService;
    private OptikistUpscaling? _upscaling;
    internal string UpscalingStatus => _upscaling?.Status ?? "Upscaling Off";

    private void Awake()
    {
        LaunchDiagnostics.Begin();
        using (LaunchDiagnostics.Measure("Configuration"))
            _configService = new PerformanceConfigService(Config);
        using (LaunchDiagnostics.Measure("Runtime initialization"))
            PerformanceRuntime.Initialize(Logger, _configService.Options);
        _configService.Changed += PerformanceRuntime.OnOptionsChanged;

        _harmony = new Harmony(PluginGuid);
        PatchCoordinator.Apply(_harmony, Logger);
        var upscalingOwner = new UnityEngine.GameObject("Optikist upscaling lifecycle");
        UnityEngine.Object.DontDestroyOnLoad(upscalingOwner);
        _upscaling = upscalingOwner.AddComponent<OptikistUpscaling>();
        _upscaling.Initialize(_configService.UpscalerSetting, _configService.UpscalingQualitySetting,
            System.IO.Path.GetDirectoryName(Info.Location)!, message => Logger.LogInfo(message), () => isActiveAndEnabled);
        SceneManager.sceneUnloaded += OnSceneUnloaded;

        if (_configService.Options.LogStartupSummary)
            Logger.LogInfo(PerformanceRuntime.CreateStartupSummary());
        LaunchDiagnostics.Mark("Optikist Awake exit");
        LaunchDiagnostics.Flush(Logger);
    }

    private void Update() => PerformanceRuntime.Tick();

    private void LateUpdate() => PerformanceRuntime.LateTick();

    private void Start()
    {
        LaunchDiagnostics.Mark("Optikist Start");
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

    private static void OnSceneUnloaded(Scene scene) => PerformanceRuntime.SceneUnloaded(scene);

    private void OnDestroy()
    {
        _upscaling?.Stop();
        LaunchDiagnostics.Shutdown();
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= PerformanceRuntime.OnOptionsChanged;

        _harmony?.UnpatchSelf();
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
    public static bool Active => Options.Enabled;

    public static void Initialize(ManualLogSource logger, PerformanceOptions options)
    {
        _logger = logger;
        Options = options;
        Options.Normalize();
        LoadingRuntime.Initialize();
        ReflectionRuntime.Initialize();
        DynamicOcclusionRuntime.Initialize(logger);
    }

    public static void Tick()
    {
        LaunchDiagnostics.Tick();
        FastGameLoadRuntime.Tick();
        DynamicOcclusionRuntime.Tick();
        GhostRuntime.Tick();
        LightingRuntime.Tick();
        ReflectionRuntime.Tick();
    }

    public static void LateTick()
    {
        CustomLightBudgetRuntime.LateTick();
        DynamicOcclusionRuntime.LateTick();
    }

    public static void OnOptionsChanged()
    {
        Options.Normalize();
        FastGameLoadRuntime.OnOptionsChanged();
        StaticMeshCombineRuntime.OnOptionsChanged();
        DynamicOcclusionRuntime.OnOptionsChanged();
        GhostRuntime.OnOptionsChanged();
        CustomLightBudgetRuntime.OnOptionsChanged();
        LightingRuntime.OnOptionsChanged();
        ReflectionRuntime.OnOptionsChanged();
    }

    public static void SceneUnloaded(Scene scene)
    {
        FastGameLoadRuntime.SceneUnloaded(scene);
        StaticMeshCombineRuntime.SceneUnloaded(scene);
        DynamicOcclusionRuntime.SceneUnloaded(scene);
        ReflectionRuntime.SceneUnloaded();
        CustomLightBudgetRuntime.SceneUnloaded();
        GhostRuntime.PruneDestroyed();
        LightingRuntime.PruneDestroyed();
    }

    public static void Shutdown()
    {
        StaticMeshCombineRuntime.Shutdown();
        DynamicOcclusionRuntime.Shutdown();
        CustomLightBudgetRuntime.Shutdown();
        FastGameLoadRuntime.Shutdown();
        LoadingRuntime.Shutdown();
        GhostRuntime.Shutdown();
        LightingRuntime.Shutdown();
        ReflectionRuntime.Shutdown();
        ReflectionSuppressionApi.Shutdown();
        _logger = null;
    }

    public static string CreateStartupSummary()
        => $"Performance mod v{Plugin.PluginVersion} loaded. Fast game load={OnOff(Options.EnableFastGameLoad)}; " +
           $"level loading budget={Options.LevelLoadBudgetMs} ms; ghost pooling={OnOff(Options.EnableInterpolationPooling)}; " +
           $"volumetric sync={OnOff(Options.EnableVolumetricStateSync)}; " +
           $"custom lights={OnOff(Options.EnableCustomLightBudget)} " +
           $"({Options.MaxCustomDirectLights}/{Options.MaxCustomVolumetricLights}/{Options.CustomLightShadowFaceBudget}); " +
           $"realtime probe throttle={OnOff(Options.EnableRealtimeProbeThrottling)}; " +
           $"camera-following racer reflections={OnOff(Options.EnableCameraOriginRacerReflections)}; " +
           $"static mesh combining={OnOff(Options.EnableStaticLevelMeshCombining)} " +
           $"({Options.StaticMeshCombineChunkSize} m/{Options.StaticMeshCombineBuildBudgetMs} ms/" +
           $"min {Options.StaticMeshCombineMinRenderers}); " +
           $"dynamic occlusion={OnOff(Options.EnableDynamicOcclusionCulling)} " +
           $"({Options.DynamicOcclusionDepthResolution}px/{Options.DynamicOcclusionQueriesPerCamera} queries/" +
           $"{Options.DynamicOcclusionQueryIntervalFrames} frames/{Options.DynamicOcclusionMinimumDistance:0.#} m) " +
           "(experimental).";

    private static string OnOff(bool value) => value ? "on" : "off";
}
