using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class PatchCoordinator
{
    public static void Apply(Harmony harmony, ManualLogSource logger)
    {
        Type gameExtensions = typeof(GeneralLevelLoader).Assembly.GetType("Extensions", true);
        Patch(harmony, logger, "legacy CSV parser", gameExtensions, "FastCSVSplit",
            new[] { typeof(string) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.FastCsvPrefix)));
        Patch(harmony, logger, "metadata raw cache", typeof(GeneralLevelLoadStatic), nameof(GeneralLevelLoadStatic.LoadLevelMetadataScriptableObject),
            new[] { typeof(FileInfo) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.MetadataPrefix)), postfix: Method(typeof(LoadingPatches), nameof(LoadingPatches.MetadataPostfix)));
        Patch(harmony, logger, "metadata warm level path", typeof(LevelManager), nameof(LevelManager.LoadLevel),
            new[] { typeof(FileInfo), typeof(bool), typeof(string) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.LoadLevelPrefix)));
        Patch(harmony, logger, "metadata cache flush", typeof(LevelManager), nameof(LevelManager.LoadAllLevels),
            new[] { typeof(UnityAction<float, string>) }, postfix: Method(typeof(LoadingPatches), nameof(LoadingPatches.LoadAllLevelsPostfix)));
        Patch(harmony, logger, "level loader prime", typeof(GeneralLevelLoader), "PrimeGeneric",
            new[] { typeof(string) }, postfix: Method(typeof(LoadingPatches), nameof(LoadingPatches.PrimeGenericPostfix)));
        Patch(harmony, logger, "v14 load budget", typeof(GeneralLevelLoader), nameof(GeneralLevelLoader.DoLoad_v14),
            Type.EmptyTypes, transpiler: Method(typeof(LoadingPatches), nameof(LoadingPatches.LevelBudgetTranspiler)));
        Patch(harmony, logger, "v15 load budget", typeof(GeneralLevelLoader), nameof(GeneralLevelLoader.DoLoad_v15),
            Type.EmptyTypes, transpiler: Method(typeof(LoadingPatches), nameof(LoadingPatches.LevelBudgetTranspiler)));

        Patch(harmony, logger, "ghost interpolation pool", typeof(NetworkedZeepkistGhost), nameof(NetworkedZeepkistGhost.AddInterpolatedState),
            null, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.AddInterpolatedStatePrefix)));
        Patch(harmony, logger, "ghost interpolation recycle", typeof(NetworkedZeepkistGhost), "Update",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.GhostUpdatePrefix)), postfix: Method(typeof(GhostPatches), nameof(GhostPatches.GhostUpdatePostfix)));
        Patch(harmony, logger, "ghost interpolation reset", typeof(NetworkedZeepkistGhost), nameof(NetworkedZeepkistGhost.Reset),
            new[] { typeof(Vector3), typeof(Quaternion) }, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.GhostResetPrefix)));
        Patch(harmony, logger, "ghost fade setup", typeof(FadeGhostModel), nameof(FadeGhostModel.DoSetup),
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.FadeSetupPrefix)), postfix: Method(typeof(GhostPatches), nameof(GhostPatches.FadeSetupPostfix)));
        Patch(harmony, logger, "ghost fade update", typeof(FadeGhostModel), "Update",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.FadeUpdatePrefix)));
        Patch(harmony, logger, "remote particle initialization", typeof(GeneralParticles), "Awake",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.ParticleAwakePrefix)));
        Patch(harmony, logger, "remote particle suspension", typeof(GeneralParticles), "Update",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.ParticleUpdatePrefix)));
        Patch(harmony, logger, "empty particle bridge callback", typeof(UnityParticlesBridge), "Start",
            Type.EmptyTypes, postfix: Method(typeof(GhostPatches), nameof(GhostPatches.BridgeStartPostfix)));
        Patch(harmony, logger, "particle emitter startup", typeof(UnityParticleCustomEmitter), "Start",
            Type.EmptyTypes, postfix: Method(typeof(GhostPatches), nameof(GhostPatches.EmitterStartPostfix)));
        Patch(harmony, logger, "particle emitter state", typeof(UnityParticleCustomEmitter), nameof(UnityParticleCustomEmitter.SetEmitting),
            new[] { typeof(bool) }, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.EmitterSetPrefix)), postfix: Method(typeof(GhostPatches), nameof(GhostPatches.EmitterSetPostfix)));
        Patch(harmony, logger, "remote ragdoll setup", typeof(FakeRagdollManagerOnline), nameof(FakeRagdollManagerOnline.DoSetup),
            Type.EmptyTypes, postfix: Method(typeof(GhostPatches), nameof(GhostPatches.RagdollSetupPostfix)));
        Patch(harmony, logger, "remote ragdoll suspension", typeof(FakeRagdollManagerOnline), "Update",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.RagdollUpdatePrefix)));
        Patch(harmony, logger, "experimental wheel scheduler", typeof(Ghost_AnimateWheel_v16), "Update",
            Type.EmptyTypes, prefix: Method(typeof(GhostPatches), nameof(GhostPatches.WheelUpdatePrefix)));

        Patch(harmony, logger, "effective light state", typeof(LightLOD), nameof(LightLOD.SetVolumetricsEnabledDisabled),
            Type.EmptyTypes, prefix: Method(typeof(LightingPatches), nameof(LightingPatches.SetVolumetricsPrefix)));
        Patch(harmony, logger, "custom light budget registration", typeof(BlockEdit_CustomLight), "Awake",
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.CustomLightAwakePostfix)));
        Patch(harmony, logger, "light LOD guards", typeof(LightLOD), "Update",
            Type.EmptyTypes,
            prefix: Method(typeof(LightingPatches), nameof(LightingPatches.LightUpdatePrefix)),
            postfix: Method(typeof(LightingPatches), nameof(LightingPatches.LightUpdatePostfix)),
            transpiler: Method(typeof(LightingPatches), nameof(LightingPatches.LightUpdateTranspiler)));
        Patch(harmony, logger, "Hx camera settings", typeof(HXVolumetricListenToSettings), "Update",
            Type.EmptyTypes, prefix: Method(typeof(LightingPatches), nameof(LightingPatches.HxListenerUpdatePrefix)));
        Patch(harmony, logger, "Hx camera startup", typeof(HXVolumetricListenToSettings), "Start",
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.HxListenerStartPostfix)));
        Patch(harmony, logger, "idle lamp watcher startup", typeof(LampBrightness), "Awake",
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.LampAwakePostfix)));
        Patch(harmony, logger, "idle lamp watcher changes", typeof(LampBrightness), nameof(LampBrightness.SkyboxChanged),
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.LampSkyboxPostfix)));
        Patch(harmony, logger, "logic light change detection", typeof(LogicScript_DynamicLight), "EarlyResolveInputs_ActiveAndGameplay",
            new[] { typeof(int) }, prefix: Method(typeof(LightingPatches), nameof(LightingPatches.LogicLightPrefix)));
        Patch(harmony, logger, "logic light draw invalidation", typeof(LogicScript_DynamicLight), nameof(LogicScript_DynamicLight.DrawBlock),
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.LogicInvalidatePostfix)));
        Patch(harmony, logger, "logic light restart invalidation", typeof(LogicScript_DynamicLight), nameof(LogicScript_DynamicLight.Restart),
            Type.EmptyTypes, postfix: Method(typeof(LightingPatches), nameof(LightingPatches.LogicInvalidatePostfix)));

        Patch(harmony, logger, "realtime probe position guards", typeof(SkyboxManager), nameof(SkyboxManager.SetRealtimeReflectionProbePosition),
            new[] { typeof(Vector3) }, prefix: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.SetRealtimePositionPrefix)));
        Patch(harmony, logger, "reflection rendering and cubemap ownership", typeof(SkyboxManager), nameof(SkyboxManager.SetToSkybox),
            null,
            postfix: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.SetToSkyboxPostfix)),
            transpiler: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.SetToSkyboxTranspiler)));
        Patch(harmony, logger, "single-player reflection renderer cache", typeof(SetupCar), nameof(SetupCar.DoCarSetupSingleplayer),
            Type.EmptyTypes, postfix: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.LocalCarSetupPostfix)));
        Patch(harmony, logger, "split-screen reflection renderer cache", typeof(SetupCar), nameof(SetupCar.DoCarSetup),
            new[] { typeof(int), typeof(Rect) }, postfix: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.LocalCarSetupPostfix)));
        Patch(harmony, logger, "online reflection renderer cache", typeof(SetupModelCar), nameof(SetupModelCar.DoCarSetup),
            new[] { typeof(CosmeticsV16), typeof(bool), typeof(bool), typeof(bool) },
            postfix: Method(typeof(ReflectionPatches), nameof(ReflectionPatches.ModelCarSetupPostfix)));

        PatchStaticMeshCombinerModule(harmony, logger);
        PatchDynamicOcclusionModule(harmony, logger);
    }

    private static void PatchDynamicOcclusionModule(Harmony harmony, ManualLogSource logger)
    {
        MethodInfo? endStart = AccessTools.Method(typeof(SetupGame), "EndStart", Type.EmptyTypes);
        if (endStart == null || endStart.ReturnType != typeof(void))
        {
            DynamicOcclusionRuntime.ConfigureModule(false);
            logger.LogWarning("Performance module 'dynamic occlusion' disabled: SetupGame.EndStart signature is missing.");
            return;
        }
        try
        {
            harmony.Patch(
                endStart,
                postfix: new HarmonyMethod(Method(
                    typeof(DynamicOcclusionPatches), nameof(DynamicOcclusionPatches.EndStartPostfix))));
            DynamicOcclusionRuntime.ConfigureModule(true);
        }
        catch (Exception exception)
        {
            DynamicOcclusionRuntime.ConfigureModule(false);
            logger.LogWarning(
                $"Performance module 'dynamic occlusion' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static void PatchStaticMeshCombinerModule(Harmony harmony, ManualLogSource logger)
    {
        MethodInfo? endStart = AccessTools.Method(typeof(SetupGame), "EndStart", Type.EmptyTypes);
        MethodInfo? register = AccessTools.Method(typeof(BlockProperties), nameof(BlockProperties.RegisterYannicBatching), Type.EmptyTypes);
        MethodInfo? combine = AccessTools.Method(
            typeof(StaticMeshCombiner),
            nameof(StaticMeshCombiner.CombineBlockMeshes),
            new[] { typeof(System.Collections.Generic.List<MeshFilter>), typeof(Vector3) });
        FieldInfo? sceneLods = AccessTools.Field(typeof(LODManager), "SceneLODs");
        if (endStart == null || register == null || combine == null ||
            endStart.ReturnType != typeof(void) || register.ReturnType != typeof(void) || combine.ReturnType != typeof(void) ||
            sceneLods == null || sceneLods.FieldType != typeof(System.Collections.Generic.List<CustomLOD>))
        {
            StaticMeshCombineRuntime.ConfigureModule(null, false);
            logger.LogWarning("Performance module 'static mesh combining' disabled: one or more target members are missing.");
            return;
        }

        try
        {
            harmony.Patch(
                endStart,
                prefix: new HarmonyMethod(Method(typeof(StaticMeshCombinePatches), nameof(StaticMeshCombinePatches.EndStartPrefix))));
            HarmonyMethod nativePrefix = new HarmonyMethod(
                Method(typeof(StaticMeshCombinePatches), nameof(StaticMeshCombinePatches.NativeBatchingPrefix)));
            harmony.Patch(register, prefix: nativePrefix);
            harmony.Patch(combine, prefix: nativePrefix);
            StaticMeshCombineRuntime.ConfigureModule(endStart, true);
        }
        catch (Exception exception)
        {
            StaticMeshCombineRuntime.ConfigureModule(null, false);
            logger.LogWarning(
                $"Performance module 'static mesh combining' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static void Patch(
        Harmony harmony,
        ManualLogSource logger,
        string module,
        Type targetType,
        string targetName,
        Type[]? arguments,
        MethodInfo? prefix = null,
        MethodInfo? postfix = null,
        MethodInfo? transpiler = null)
    {
        try
        {
            MethodInfo? original = arguments == null
                ? AccessTools.Method(targetType, targetName)
                : AccessTools.Method(targetType, targetName, arguments);
            if (original == null)
            {
                logger.LogWarning($"Performance module '{module}' disabled: target method missing.");
                return;
            }

            harmony.Patch(
                original,
                prefix == null ? null : new HarmonyMethod(prefix),
                postfix == null ? null : new HarmonyMethod(postfix),
                transpiler == null ? null : new HarmonyMethod(transpiler));
        }
        catch (Exception exception)
        {
            logger.LogWarning($"Performance module '{module}' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static MethodInfo Method(Type type, string name)
        => AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name);
}
