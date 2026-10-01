using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;

namespace ZeepCentraal.Optikist;

internal static class PatchCoordinator
{
    public static void Apply(Harmony harmony, ManualLogSource logger)
    {
        PatchModuleInstaller.Install(harmony, logger, "fan scratch",
            new PatchSpec(typeof(Fan), "FixedUpdate", typeof(FanPatches),
                prefix: nameof(FanPatches.Prefix), transpiler: nameof(FanPatches.Transpiler), finalizer: nameof(FanPatches.Finalizer)));
        PatchModuleInstaller.Install(harmony, logger, "received level assembly",
            new PatchSpec(typeof(SetupGame), "OnLevelDataReceived", typeof(ReceivedLevelPatches),
                transpiler: nameof(ReceivedLevelPatches.Transpiler)));
        PatchModuleInstaller.Install(harmony, logger, "particle and checkpoint materials",
            new PatchSpec(typeof(ParticleBase), "DoTrail", typeof(MaterialLifetimePatches),
                transpiler: nameof(MaterialLifetimePatches.ParticleTranspiler)),
            new PatchSpec(typeof(ParticleBase), "OnDestroy", typeof(MaterialLifetimePatches),
                prefix: nameof(MaterialLifetimePatches.ParticleDestroyPrefix)),
            new PatchSpec(typeof(CheckpointGlowController), "Start", typeof(MaterialLifetimePatches),
                transpiler: nameof(MaterialLifetimePatches.CheckpointTranspiler)),
            new PatchSpec(typeof(CheckpointGlowController), "GiveNewMaterial", typeof(MaterialLifetimePatches),
                transpiler: nameof(MaterialLifetimePatches.CheckpointTranspiler)),
            new PatchSpec(typeof(CheckpointGlowController), "Update", typeof(MaterialLifetimePatches),
                transpiler: nameof(MaterialLifetimePatches.CheckpointTranspiler)));
        NumericalJobs.Configure(PatchModuleInstaller.Install(harmony, logger, "mesh LOD scheduling and numerical snapshots",
            new PatchSpec(typeof(LODManager), "GetTriangleIndexCount", typeof(MeshLodPatches), prefix: nameof(MeshLodPatches.IndexCountPrefix), preflight: NumericalJobs.ValidateContracts),
            new PatchSpec(typeof(LODManager), "Update", typeof(MeshLodPatches), prefix: nameof(MeshLodPatches.UpdatePrefix)),
            new PatchSpec(typeof(CustomLOD), "DoLODShadows", typeof(MeshLodPatches),
                prefix: nameof(MeshLodPatches.ShadowPrefix), postfix: nameof(MeshLodPatches.ShadowPostfix)),
            new PatchSpec(typeof(LODManager), "Register", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix)),
            new PatchSpec(typeof(LODManager), "Deregister", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix)),
            new PatchSpec(typeof(LODManager), "Clear", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix))));
        ParticlePoolRuntime.Configure(PatchModuleInstaller.Install(harmony, logger, "particle pool queues and warmup",
            new PatchSpec(typeof(GeneralParticles), "DoAwake", typeof(ParticlePoolRuntime), postfix: nameof(ParticlePoolRuntime.AwakePostfix)),
            new PatchSpec(typeof(GeneralParticles), "FreeParticle", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
            new PatchSpec(typeof(GeneralParticles), "SpawnParticle", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
            new PatchSpec(typeof(GeneralParticles), "DoReset", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
            new PatchSpec(typeof(GeneralParticles), "OnDestroy", typeof(ParticlePoolRuntime), prefix: nameof(ParticlePoolRuntime.DestroyPrefix))));
        ThumbnailRuntime.Configure(PatchModuleInstaller.Install(harmony, logger, "thumbnail browsing",
            new PatchSpec(typeof(ThumbnailManager), "GetLevelThumbnailAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.LevelPrefix)),
            new PatchSpec(typeof(ThumbnailManager), "TryGetLevelThumbnail", typeof(ThumbnailRuntime), postfix: nameof(ThumbnailRuntime.CacheLookupPostfix)),
            new PatchSpec(typeof(ThumbnailManager), "GetWorkshopTextureAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.WorkshopPrefix)),
            new PatchSpec(typeof(ThumbnailManager), "EvictLeastRecentlyUsedThumbnail", typeof(ThumbnailRuntime),
                prefix: nameof(ThumbnailRuntime.EvictPrefix), fieldTypes: new[] { ThumbnailRuntime.CachedType }, preflight: ThumbnailRuntime.Prepare),
            new PatchSpec(typeof(SelectNextLevelMenu), "ReloadImages", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.ReloadPrefix)),
            new PatchSpec(typeof(SelectNextLevelMenu), "LoadImageAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.ImagePrefix)),
            new PatchSpec(typeof(SelectNextLevelMenu), "Begin", typeof(ThumbnailPatches), transpiler: nameof(ThumbnailPatches.BeginTranspiler))));
        SelectedLevelRuntime.Configure(PatchModuleInstaller.Install(harmony, logger, "selected level preparation",
            new PatchSpec(typeof(SetupGame), "LoadOfflineLevel", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.OfflinePrefix), fieldTypes: new[] { typeof(LevelManager) }),
            new PatchSpec(typeof(SetupGame), "TryToPrimeOnlineLevel", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.OnlinePrefix)),
            new PatchSpec(typeof(SetupGame), "OnLevelDataReceived", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.ReceivedPrefix)),
            new PatchSpec(typeof(SetupGame), "FinishLoading", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.FinishPrefix), transpiler: nameof(SelectedLevelRuntime.FinishTranspiler)),
            new PatchSpec(typeof(SetupGame), "OnDisable", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.CancelPrefix)),
            new PatchSpec(typeof(SetupGame), "OnDestroy", typeof(SelectedLevelRuntime), prefix: nameof(SelectedLevelRuntime.CancelPrefix))));
        PatchFastGameLoadModule(harmony, logger);

        Type gameExtensions = typeof(GeneralLevelLoader).Assembly.GetType("Extensions", true);
        Patch(harmony, logger, "legacy CSV parser", gameExtensions, "FastCSVSplit",
            new[] { typeof(string) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.FastCsvPrefix)));
        Patch(harmony, logger, "metadata raw cache", typeof(GeneralLevelLoadStatic), nameof(GeneralLevelLoadStatic.LoadLevelMetadataScriptableObject),
            new[] { typeof(FileInfo) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.MetadataPrefix)), postfix: Method(typeof(LoadingPatches), nameof(LoadingPatches.MetadataPostfix)));
        Patch(harmony, logger, "metadata warm level path", typeof(LevelManager), nameof(LevelManager.LoadLevel),
            new[] { typeof(FileInfo), typeof(bool), typeof(string) }, prefix: Method(typeof(LoadingPatches), nameof(LoadingPatches.LoadLevelPrefix)));
        Patch(harmony, logger, "level loader prime", typeof(GeneralLevelLoader), "PrimeGeneric",
            new[] { typeof(string) }, postfix: Method(typeof(LoadingPatches), nameof(LoadingPatches.PrimeGenericPostfix)));
        Patch(harmony, logger, "v14 load budget", typeof(GeneralLevelLoader), nameof(GeneralLevelLoader.DoLoad_v14),
            Type.EmptyTypes, transpiler: Method(typeof(LoadingPatches), nameof(LoadingPatches.LevelBudgetTranspiler)));
        Patch(harmony, logger, "v15 load budget", typeof(GeneralLevelLoader), nameof(GeneralLevelLoader.DoLoad_v15),
            Type.EmptyTypes, transpiler: Method(typeof(LoadingPatches), nameof(LoadingPatches.LevelBudgetTranspiler)));

        PatchFadeModule(harmony, logger);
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
        RemoteWheelJobs.Configure(PatchModuleInstaller.Install(harmony, logger, "remote wheel jobs",
            new PatchSpec(typeof(Ghost_AnimateWheel_v16), "Start", typeof(RemoteWheelJobs),
                postfix: nameof(RemoteWheelJobs.StartPostfix), preflight: RemoteWheelJobs.ValidateEngine),
            new PatchSpec(typeof(Ghost_AnimateWheel_v16), "Update", typeof(GhostPatches),
                prefix: nameof(GhostPatches.WheelUpdatePrefix))));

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
            new[] { typeof(int), typeof(bool), typeof(SkyboxCreator_DataObject), typeof(bool), typeof(bool) },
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

    private static void PatchFastGameLoadModule(Harmony harmony, ManualLogSource logger)
    {
        MethodInfo? gameLoader = PatchContractRuntime.Method(typeof(GameLoader), "BeginLoading", Type.EmptyTypes);
        MethodInfo? parallelLoader = PatchContractRuntime.Method(typeof(GameLoader), "BeginParallelLoading", Type.EmptyTypes);
        MethodInfo? catalog = PatchContractRuntime.Method(
            typeof(LevelManager), nameof(LevelManager.LoadAllLevels), new[] { typeof(UnityAction<float, string>) });
        MethodInfo? intro = PatchContractRuntime.Method(typeof(LoadIntroScene2), "Update", Type.EmptyTypes);
        MethodInfo? folders = PatchContractRuntime.Method(typeof(OnStartupCopyZeepkistFolder), "Awake", Type.EmptyTypes);
        MethodInfo? playerAwake = PatchContractRuntime.Method(typeof(PlayerManager), "Awake", Type.EmptyTypes);
        MethodInfo? playerStartDelayed = PatchContractRuntime.Method(typeof(PlayerManager), "StartDelayed", Type.EmptyTypes);
        MethodInfo? progressionLoad = PatchContractRuntime.Method(
            typeof(ProgressionManager), nameof(ProgressionManager.LoadProgression), Type.EmptyTypes);
        string[] gameLoaderFields = { "Status", "ProgressSlider", "LoadingPanel", "listenToLoading" };
        string[] levelManagerFields =
        {
            "LevelDictionary", "OverviewDirectory", "AdventureDirectory", "LocalDirectory",
            "WorkshopDirectory", "WorkshopAuthorDirectory", "AuthorDirectories", "globalWorkshopDir",
            "AllAdventureLevels",
        };
        string[] cosmeticFields =
        {
            "display_zeepkists_index", "display_hats_index", "display_colors_index",
            "display_glasses_index", "display_wheel_index", "display_paraglider_index",
            "display_horn_index",
        };
        bool valid = gameLoader != null && gameLoader.ReturnType == typeof(void) &&
                     parallelLoader != null && parallelLoader.ReturnType == typeof(void) &&
                     PatchContractRuntime.ValidateFields(typeof(GameLoader), typeof(LevelManager), typeof(LoadIntroScene2),
                         typeof(WorkshopManager), typeof(ReplayManager), typeof(ProgressionManager), typeof(CosmeticWardrobe)) &&
                     PatchContractRuntime.Method(typeof(BackupPruner), "RunBackupPrune", new[] { typeof(Action<long>) }) != null &&
                     PatchContractRuntime.Method(typeof(BackupPruner), "FormatBytesShort", new[] { typeof(long) }) != null &&
                     PatchContractRuntime.Method(typeof(LevelManager), "GetOrLoadAdventureLevel", new[] { typeof(string) }) != null &&
                     PatchContractRuntime.Method(typeof(GameLoader), "OnLevelLoadingProgress",
                         new[] { typeof(float), typeof(string) }) is MethodInfo progressMethod &&
                     progressMethod.ReturnType == typeof(void) &&
                     catalog != null && catalog.ReturnType == typeof(Task) &&
                     intro != null && intro.ReturnType == typeof(void) &&
                     folders != null && folders.ReturnType == typeof(void) &&
                     playerAwake != null && playerAwake.ReturnType == typeof(void) &&
                     playerStartDelayed != null && playerStartDelayed.ReturnType == typeof(IEnumerator) &&
                     progressionLoad != null && progressionLoad.ReturnType == typeof(void) &&
                     gameLoaderFields.All(name => AccessTools.Field(typeof(GameLoader), name) != null) &&
                     levelManagerFields.All(name => AccessTools.Field(typeof(LevelManager), name) != null) &&
                     AccessTools.Field(typeof(WorkshopManager), "WorkshopInfoDictionary") != null &&
                     AccessTools.Field(typeof(ReplayManager), "ReplayDirectory") != null &&
                     AccessTools.Field(typeof(ReplayManager), "Replays") != null &&
                     AccessTools.Field(typeof(ProgressionManager), "ProgressionFile") != null &&
                     AccessTools.Field(typeof(ProgressionManager), "progFileExtension") != null &&
                     AccessTools.Field(typeof(ProgressionManager), "Progression") != null &&
                     PatchContractRuntime.Method(
                         typeof(ProgressionManager), "GenerateNewAdventureCosmetic", Type.EmptyTypes) != null &&
                     cosmeticFields.All(name => AccessTools.Field(typeof(CosmeticWardrobe), name) != null);
        if (!valid)
        {
            FastGameLoadRuntime.ConfigureModule(false);
            logger.LogWarning($"Performance module 'fast game load' disabled: {PatchContractRuntime.LastError}.");
            return;
        }

        MethodInfo[] guarded = { gameLoader!, parallelLoader!, catalog!, intro!, folders!, playerStartDelayed!, progressionLoad!, playerAwake! };
        if (guarded.Any(HasForeignLaunchPatch))
        {
            FastGameLoadRuntime.ConfigureModule(false);
            logger.LogWarning(
                "Performance module 'fast game load' disabled: another mod prefixes or transpiles a launch-loading target.");
            return;
        }

        try
        {
            harmony.Patch(gameLoader!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.GameLoaderPrefix))));
            harmony.Patch(parallelLoader!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.GameLoaderPrefix))));
            harmony.Patch(catalog!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.LevelCatalogPrefix))));
            harmony.Patch(intro!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.IntroSceneUpdatePrefix))));
            harmony.Patch(folders!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.StartupFoldersPrefix))));
            harmony.Patch(playerAwake!, postfix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.PlayerManagerAwakePostfix))));
            harmony.Patch(playerStartDelayed!, postfix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.PlayerStartDelayedPostfix))));
            harmony.Patch(progressionLoad!, prefix: new HarmonyMethod(Method(
                typeof(FastGameLoadPatches), nameof(FastGameLoadPatches.ProgressionLoadPrefix))));
            FastGameLoadRuntime.ConfigureModule(true);
        }
        catch (Exception exception)
        {
            foreach (MethodInfo target in guarded) harmony.Unpatch(target, HarmonyPatchType.All, harmony.Id);
            FastGameLoadRuntime.ConfigureModule(false);
            logger.LogWarning(
                $"Performance module 'fast game load' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static bool HasForeignLaunchPatch(MethodInfo method)
    {
        Patches? patches = Harmony.GetPatchInfo(method);
        if (patches == null)
            return false;
        return patches.Prefixes.Any(patch => patch.owner != Plugin.PluginGuid) ||
               patches.Transpilers.Any(patch => patch.owner != Plugin.PluginGuid);
    }

    private static void PatchDynamicOcclusionModule(Harmony harmony, ManualLogSource logger)
    {
        MethodInfo? endStart = PatchContractRuntime.Method(typeof(SetupGame), "EndStart", Type.EmptyTypes);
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
            harmony.Unpatch(endStart, Method(typeof(DynamicOcclusionPatches), nameof(DynamicOcclusionPatches.EndStartPostfix)));
            DynamicOcclusionRuntime.ConfigureModule(false);
            logger.LogWarning(
                $"Performance module 'dynamic occlusion' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static void PatchStaticMeshCombinerModule(Harmony harmony, ManualLogSource logger)
    {
        MethodInfo? endStart = PatchContractRuntime.Method(typeof(SetupGame), "EndStart", Type.EmptyTypes);
        MethodInfo? register = PatchContractRuntime.Method(typeof(BlockProperties), nameof(BlockProperties.RegisterYannicBatching), Type.EmptyTypes);
        MethodInfo? combine = PatchContractRuntime.Method(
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
            harmony.Unpatch(endStart, Method(typeof(StaticMeshCombinePatches), nameof(StaticMeshCombinePatches.EndStartPrefix)));
            harmony.Unpatch(register, Method(typeof(StaticMeshCombinePatches), nameof(StaticMeshCombinePatches.NativeBatchingPrefix)));
            harmony.Unpatch(combine, Method(typeof(StaticMeshCombinePatches), nameof(StaticMeshCombinePatches.NativeBatchingPrefix)));
            StaticMeshCombineRuntime.ConfigureModule(null, false);
            logger.LogWarning(
                $"Performance module 'static mesh combining' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static void PatchFadeModule(Harmony harmony, ManualLogSource logger)
    {
        var installed = new System.Collections.Generic.List<(MethodInfo Target, MethodInfo Patch)>();
        try
        {
            MethodInfo Require(Type type, string name)
            {
                MethodInfo? method = PatchContractRuntime.Method(type, name, Type.EmptyTypes);
                if (method == null || method.IsStatic || method.ReturnType != typeof(void))
                    throw new MissingMethodException(type.FullName, name);
                return method;
            }

            MethodInfo cosmetics = Require(typeof(NetworkedZeepkistGhost), "UpdateGhostModel");
            MethodInfo setup = Require(typeof(FadeGhostModel), "DoSetup");
            MethodInfo update = Require(typeof(FadeGhostModel), "Update");
            if (AccessTools.Field(typeof(FadeGhostModel), "localMaterial")?.FieldType != typeof(Material) ||
                AccessTools.Field(typeof(NetworkedZeepkistGhost), "ghostFader")?.FieldType != typeof(FadeGhostModel))
                throw new MissingFieldException("Ghost fade material contract changed.");

            void Install(MethodInfo target, string name, bool postfix = false)
            {
                MethodInfo patch = Method(typeof(GhostPatches), name);
                if (!PatchContractRuntime.ValidateFields(target.DeclaringType!))
                    throw new InvalidOperationException(PatchContractRuntime.LastError);
                PatchContractRuntime.ValidateInjection(target, patch);
                installed.Add((target, patch));
                harmony.Patch(target, prefix: postfix ? null : new HarmonyMethod(patch),
                    postfix: postfix ? new HarmonyMethod(patch) : null);
            }

            Install(cosmetics, nameof(GhostPatches.GhostModelSetupPrefix));
            Install(setup, nameof(GhostPatches.FadeSetupPrefix));
            Install(setup, nameof(GhostPatches.FadeSetupPostfix), true);
            Install(update, nameof(GhostPatches.FadeUpdatePrefix));
        }
        catch (Exception exception)
        {
            foreach (var patch in installed)
                harmony.Unpatch(patch.Target, patch.Patch);
            logger.LogWarning($"Performance module 'ghost fade caching' disabled: {exception.GetBaseException().Message}");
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
        MethodInfo? original = null;
        try
        {
            original = arguments == null
                ? PatchContractRuntime.Method(targetType, targetName)
                : PatchContractRuntime.Method(targetType, targetName, arguments);
            if (original == null || !PatchContractRuntime.ValidateFields(targetType))
            {
                logger.LogWarning($"Performance module '{module}' disabled: {PatchContractRuntime.LastError}.");
                return;
            }

            PatchContractRuntime.ValidateInjection(original, prefix, postfix);
            harmony.Patch(
                original,
                prefix == null ? null : new HarmonyMethod(prefix),
                postfix == null ? null : new HarmonyMethod(postfix),
                transpiler == null ? null : new HarmonyMethod(transpiler));
        }
        catch (Exception exception)
        {
            if (original != null)
                foreach (MethodInfo? patch in new[] { prefix, postfix, transpiler })
                    if (patch != null) harmony.Unpatch(original, patch);
            logger.LogWarning($"Performance module '{module}' disabled: {exception.GetBaseException().Message}");
        }
    }

    private static MethodInfo Method(Type type, string name)
        => AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name);
}
