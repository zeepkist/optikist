using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.SceneManagement;
using ZeepSDK.Settings;

namespace ZeepCentraal.ZeepkistPerformance;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.6.1")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.zeepkist.performance";
    public const string PluginName = "ZeepCentraal Zeepkist Performance";
    public const string PluginVersion = "1.1.0";

    private Harmony? _harmony;
    private PerformanceSettings? _settings;

    private void Awake()
    {
        _settings = new PerformanceSettings(this);
        PerformanceRuntime.Initialize(Logger, _settings.Options);
        _settings.Changed += PerformanceRuntime.OnOptionsChanged;
        SettingsApi.RegisterModSettingsDrawers(this, _ => new[] { _settings.CreateDrawer() });
        SettingsApi.ModSettingsWindowClosed += _settings.Save;

        _harmony = new Harmony(PluginGuid);
        PatchCoordinator.Apply(_harmony, Logger);
        SceneManager.sceneUnloaded += OnSceneUnloaded;

        if (_settings.Options.LogStartupSummary)
            Logger.LogInfo(PerformanceRuntime.CreateStartupSummary());
    }

    private void Update() => PerformanceRuntime.Tick();

    private void LateUpdate() => PerformanceRuntime.LateTick();

    private static void OnSceneUnloaded(Scene scene) => PerformanceRuntime.SceneUnloaded(scene);

    private void OnDestroy()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_settings != null)
        {
            SettingsApi.ModSettingsWindowClosed -= _settings.Save;
            _settings.Changed -= PerformanceRuntime.OnOptionsChanged;
        }

        _harmony?.UnpatchSelf();
        PerformanceRuntime.Shutdown();
        _settings?.Dispose();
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
    }

    public static void Tick()
    {
        GhostRuntime.Tick();
        LightingRuntime.Tick();
        ReflectionRuntime.Tick();
    }

    public static void LateTick() => CustomLightBudgetRuntime.LateTick();

    public static void OnOptionsChanged()
    {
        Options.Normalize();
        GhostRuntime.OnOptionsChanged();
        CustomLightBudgetRuntime.OnOptionsChanged();
        LightingRuntime.OnOptionsChanged();
        ReflectionRuntime.OnOptionsChanged();
    }

    public static void SceneUnloaded(Scene scene)
    {
        ReflectionRuntime.SceneUnloaded();
        CustomLightBudgetRuntime.SceneUnloaded();
        GhostRuntime.PruneDestroyed();
        LightingRuntime.PruneDestroyed();
    }

    public static void Shutdown()
    {
        CustomLightBudgetRuntime.Shutdown();
        LoadingRuntime.Shutdown();
        GhostRuntime.Shutdown();
        LightingRuntime.Shutdown();
        ReflectionRuntime.Shutdown();
        _logger = null;
    }

    public static string CreateStartupSummary()
        => $"Performance mod loaded. Loading budget={Options.LevelLoadBudgetMs} ms; " +
           $"metadata cache={OnOff(Options.EnableMetadataCache)}; ghost pooling={OnOff(Options.EnableInterpolationPooling)}; " +
           $"volumetric sync={OnOff(Options.EnableVolumetricStateSync)}; " +
           $"custom lights={OnOff(Options.EnableCustomLightBudget)} " +
           $"({Options.MaxCustomDirectLights}/{Options.MaxCustomVolumetricLights}/{Options.CustomLightShadowFaceBudget}); " +
           $"realtime probe throttle={OnOff(Options.EnableRealtimeProbeThrottling)} (experimental).";

    private static string OnOff(bool value) => value ? "on" : "off";
}
