using BepInEx;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.6.1")]
[BepInDependency("zeepcentraal.zeepkist.performance", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.zeepkist.performance.dxr-spike";
    public const string PluginName = "ZeepCentraal DXR Rendering Spike";
    public const string PluginVersion = "0.2.0";

    private DxrConfigService? _configService;
    private Harmony? _harmony;

    private void Awake()
    {
        _configService = new DxrConfigService(Config, this);
        DxrRuntimeV2.Initialize(Logger, _configService.Options);
        _configService.Changed += DxrRuntimeV2.OnOptionsChanged;
        try
        {
            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(DxrLifecyclePatches));
        }
        catch (System.Exception exception)
        {
            Logger.LogWarning($"DXR lifecycle invalidation patches unavailable; scene and subject tracking remain active: {exception.Message}");
            _harmony = null;
        }
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void Update() => DxrRuntimeV2.Tick();

    private static void OnSceneUnloaded(Scene scene) => DxrRuntimeV2.SceneUnloaded();

    private void OnDestroy()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= DxrRuntimeV2.OnOptionsChanged;
        _harmony?.UnpatchSelf();
        _harmony = null;
        DxrRuntimeV2.Shutdown();
        _configService?.Dispose();
    }
}

[HarmonyPatch]
internal static class DxrLifecyclePatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(SetupCar), nameof(SetupCar.DoCarSetupSingleplayer));
        yield return AccessTools.Method(typeof(SetupCar), nameof(SetupCar.DoCarSetup), new[] { typeof(int), typeof(UnityEngine.Rect) });
        yield return AccessTools.Method(typeof(SetupModelCar), nameof(SetupModelCar.DoCarSetup));
        yield return AccessTools.Method(typeof(NetworkedGhostSpawner), nameof(NetworkedGhostSpawner.Spawn));
        yield return AccessTools.Method(typeof(EnableFlyingCamera2), nameof(EnableFlyingCamera2.ToggleFlyingCamera), new[] { typeof(bool) });
    }

    [HarmonyPostfix]
    private static void GeometryChanged() => DxrRuntimeV2.InvalidateGeometry();
}
