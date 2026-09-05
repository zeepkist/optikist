using BepInEx;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("ZeepSDK", "2.6.1")]
[BepInDependency("zeepcentraal.zeepkist.performance", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "zeepcentraal.zeepkist.performance.dxr-spike";
    public const string PluginName = "Raykist";
    public const string PluginVersion = "0.4.0";

    private DxrConfigService? _configService;
    private Harmony? _harmony;

    private void Awake()
    {
        _configService = new DxrConfigService(Config);
        DxrRuntimeV2.Initialize(Logger, _configService.Options);
        _configService.Changed += DxrRuntimeV2.OnOptionsChanged;
        try
        {
            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(Assembly.GetExecutingAssembly());
            DxrRuntimeV2.SetHxHooksReady(DxrHxPatchContract.IsValid());
        }
        catch (System.Exception exception)
        {
            Logger.LogWarning($"DXR lifecycle invalidation patches unavailable; scene and subject tracking remain active: {exception.Message}");
            DxrRuntimeV2.SetHxHooksReady(false);
            _harmony?.UnpatchSelf();
            _harmony = null;
        }
        Camera.onPreCull += DxrRuntimeV2.PreCull;
        Camera.onPreRender += DxrRuntimeV2.PrepareFrame;
        Camera.onPostRender += DxrRuntimeV2.PostRender;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void Update() => DxrRuntimeV2.Tick();

    private void Start()
    {
        if (_configService == null)
            return;

        try
        {
            _configService.RegisterSettingsUi(this);
            Logger.LogInfo("DXR settings tabs registered with ZeepSDK.");
        }
        catch (System.Exception exception)
        {
            Logger.LogWarning(
                $"DXR settings tabs could not be registered; runtime remains active: {exception.Message}");
        }
    }

    private static void OnSceneUnloaded(Scene scene) => DxrRuntimeV2.SceneUnloaded();

    private void OnDestroy()
    {
        Camera.onPreCull -= DxrRuntimeV2.PreCull;
        Camera.onPreRender -= DxrRuntimeV2.PrepareFrame;
        Camera.onPostRender -= DxrRuntimeV2.PostRender;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        if (_configService != null)
            _configService.Changed -= DxrRuntimeV2.OnOptionsChanged;
        _harmony?.UnpatchSelf();
        DxrRuntimeV2.SetHxHooksReady(false);
        _harmony = null;
        DxrRuntimeV2.Shutdown();
        try
        {
            _configService?.ClearSettingsUi();
        }
        catch (System.Exception exception)
        {
            Logger.LogWarning($"DXR settings tabs could not be cleared: {exception.Message}");
        }
        _configService?.Dispose();
    }
}

internal static class DxrHxPatchContract
{
    public static bool IsValid()
        => Has(typeof(HxVolumetricCamera), "OnPreCull") &&
           Has(typeof(HxVolumetricCamera), nameof(HxVolumetricCamera.Update)) &&
           Has(typeof(HxVolumetricCamera), nameof(HxVolumetricCamera.EventOnRenderImage)) &&
           Has(typeof(HxVolumetricCamera), "CreateLightbuffers") &&
           Has(typeof(HxVolumetricLight), nameof(HxVolumetricLight.BuildBuffer)) &&
           Has(typeof(HxVolumetricLight), "Update") &&
           Has(typeof(HxVolumetricLight), nameof(HxVolumetricLight.UpdatePosition)) &&
           Has(typeof(HxVolumetricImageEffect), "OnRenderImage") &&
           Has(typeof(HxVolumetricImageEffectOpaque), "OnRenderImage") &&
           Has(typeof(HxVolumetricCamera), "OnEnable") &&
           Has(typeof(HxVolumetricCamera), "OnDisable") &&
           Has(typeof(HxVolumetricLight), "OnEnable") &&
           Has(typeof(HxVolumetricLight), "OnDisable");

    private static bool Has(System.Type type, string method)
        => AccessTools.Method(type, method) != null;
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
        yield return AccessTools.Method(typeof(FlyingCameraScript), nameof(FlyingCameraScript.SetCurrentZeepkist));
        yield return AccessTools.Method(
            typeof(DamageCharacterScript),
            nameof(DamageCharacterScript.KillCharacter),
            new[] { typeof(bool), typeof(string), typeof(DamageCharacterScript.DeathReasonEnum) });
    }

    [HarmonyPostfix]
    private static void GeometryChanged() => DxrRuntimeV2.InvalidateGeometry();
}

[HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.SetActiveCameraReference))]
internal static class DxrActiveCameraPatch
{
    [HarmonyPostfix]
    private static void Changed(int playerNumZeroIndexed, UnityEngine.Camera newActiveCamera)
        => DxrRuntimeV2.ActiveCameraChanged(playerNumZeroIndexed, newActiveCamera);
}

[HarmonyPatch]
internal static class DxrHxRenderGuards
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodBase? preCull = AccessTools.Method(typeof(HxVolumetricCamera), "OnPreCull");
        MethodBase? myPreCull = AccessTools.Method(typeof(HxVolumetricCamera), "MyPreCull");
        MethodBase? cameraUpdate = AccessTools.Method(typeof(HxVolumetricCamera), nameof(HxVolumetricCamera.Update));
        MethodBase? eventOnRenderImage = AccessTools.Method(
            typeof(HxVolumetricCamera),
            nameof(HxVolumetricCamera.EventOnRenderImage));
        MethodBase? createLightBuffers = AccessTools.Method(typeof(HxVolumetricCamera), "CreateLightbuffers");
        MethodBase? buildBuffer = AccessTools.Method(typeof(HxVolumetricLight), nameof(HxVolumetricLight.BuildBuffer));
        MethodBase? lightUpdate = AccessTools.Method(typeof(HxVolumetricLight), "Update");
        MethodBase? updatePosition = AccessTools.Method(typeof(HxVolumetricLight), nameof(HxVolumetricLight.UpdatePosition));

        if (preCull != null)
            yield return preCull;
        if (myPreCull != null)
            yield return myPreCull;
        if (cameraUpdate != null)
            yield return cameraUpdate;
        if (eventOnRenderImage != null)
            yield return eventOnRenderImage;
        if (createLightBuffers != null)
            yield return createLightBuffers;
        if (buildBuffer != null)
            yield return buildBuffer;
        if (lightUpdate != null)
            yield return lightUpdate;
        if (updatePosition != null)
            yield return updatePosition;
    }

    [HarmonyPrefix]
    private static bool Guard() => !DxrRuntimeV2.OwnsHxRendering;
}

[HarmonyPatch(typeof(HxVolumetricImageEffect), "OnRenderImage")]
internal static class DxrHxImageEffectGuard
{
    [HarmonyPrefix]
    private static bool Prefix(UnityEngine.RenderTexture src, UnityEngine.RenderTexture dest)
    {
        if (!DxrRuntimeV2.OwnsHxRendering)
            return true;
        UnityEngine.Graphics.Blit(src, dest);
        return false;
    }
}

[HarmonyPatch(typeof(HxVolumetricImageEffectOpaque), "OnRenderImage")]
internal static class DxrHxOpaqueImageEffectGuard
{
    [HarmonyPrefix]
    private static bool Prefix(UnityEngine.RenderTexture src, UnityEngine.RenderTexture dest)
    {
        if (!DxrRuntimeV2.OwnsHxRendering)
            return true;
        UnityEngine.Graphics.Blit(src, dest);
        return false;
    }
}

[HarmonyPatch]
internal static class DxrHxLifecyclePatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (System.Type type in new[]
                 {
                     typeof(HxVolumetricCamera),
                     typeof(HxVolumetricLight),
                     typeof(HxDensityVolume),
                     typeof(HxVolumetricParticleSystem),
                     typeof(HxVolumetricImageEffect),
                     typeof(HxVolumetricImageEffectOpaque),
                 })
        {
            // Image-effect variants do not all implement these optional callbacks.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodBase? enabled = type.GetMethod("OnEnable", flags, null, System.Type.EmptyTypes, null);
            MethodBase? disabled = type.GetMethod("OnDisable", flags, null, System.Type.EmptyTypes, null);
            MethodBase? destroyed = type.GetMethod("OnDestroy", flags, null, System.Type.EmptyTypes, null);
            if (enabled != null)
                yield return enabled;
            if (disabled != null)
                yield return disabled;
            if (destroyed != null)
                yield return destroyed;
        }
    }

    [HarmonyPostfix]
    private static void Changed(UnityEngine.MonoBehaviour __instance, MethodBase __originalMethod)
        => DxrRuntimeV2.ObserveHxLifecycle(__instance, __originalMethod.Name);
}

[HarmonyPatch]
internal static class DxrPerformanceBudgetPatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        System.Type? runtime = AccessTools.TypeByName("ZeepCentraal.ZeepkistPerformance.LightingRuntime");
        MethodBase? target = runtime == null
            ? null
            : AccessTools.Method(runtime, "SetCustomBudgetState");
        if (target != null)
            yield return target;
    }

    [HarmonyPostfix]
    private static void Changed(
        LightLOD lod,
        bool active,
        bool directAllowed,
        bool volumetricAllowed,
        bool shadowAllowed)
        => DxrRuntimeV2.ObservePerformanceBudget(
            lod,
            active,
            directAllowed,
            volumetricAllowed,
            shadowAllowed);
}
