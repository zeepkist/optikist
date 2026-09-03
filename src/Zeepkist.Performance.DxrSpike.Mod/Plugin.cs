using BepInEx;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.6.1")]
[BepInDependency("zeepcentraal.zeepkist.performance", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.zeepkist.performance.dxr-spike";
    public const string PluginName = "ZeepCentraal DXR Reflections Spike";
    public const string PluginVersion = "0.1.0";

    private DxrConfigService? _configService;

    private void Awake()
    {
        _configService = new DxrConfigService(Config, this);
        DxrRuntime.Initialize(Logger, _configService.Options);
        _configService.Changed += DxrRuntime.OnOptionsChanged;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void Update() => DxrRuntime.Tick();

    private static void OnSceneUnloaded(Scene scene) => DxrRuntime.SceneUnloaded();

    private void OnDestroy()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= DxrRuntime.OnOptionsChanged;
        DxrRuntime.Shutdown();
        _configService?.Dispose();
    }
}
