using System;
using BepInEx.Logging;
using HarmonyLib;

namespace ZeepCentraal.Optikist;

internal static class PatchCoordinator
{
    public static void Apply(Harmony harmony, ManualLogSource logger)
    {
        PerformanceRuntime.CheckRecording();
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.PlayerHints,
            new PatchSpec(typeof(DrawPlayersIndicator), "Update", typeof(InterfacePatches),
                prefix: nameof(InterfacePatches.IndicatorPrefix), postfix: nameof(InterfacePatches.IndicatorPostfix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.SliderCorners,
            new PatchSpec(typeof(LEV_SliderHandleSize), "Update", typeof(InterfacePatches),
                prefix: nameof(InterfacePatches.SliderPrefix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Hierarchy,
            new PatchSpec(typeof(CustomLOD), "GetKidsRecursive", typeof(HierarchyPatches),
                prefix: nameof(HierarchyPatches.Prefix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Fan,
            new PatchSpec(typeof(Fan), "FixedUpdate", typeof(FanPatches),
                prefix: nameof(FanPatches.Prefix), transpiler: nameof(FanPatches.Transpiler), finalizer: nameof(FanPatches.Finalizer)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Materials,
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
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.MeshLod,
            new PatchSpec(typeof(LODManager), "GetTriangleIndexCount", typeof(MeshLodPatches), prefix: nameof(MeshLodPatches.IndexCountPrefix), preflight: MeshLodPatches.Prepare),
            new PatchSpec(typeof(LODManager), "Update", typeof(MeshLodPatches), prefix: nameof(MeshLodPatches.UpdatePrefix)),
            new PatchSpec(typeof(CustomLOD), "DoLODShadows", typeof(MeshLodPatches),
                prefix: nameof(MeshLodPatches.ShadowPrefix), postfix: nameof(MeshLodPatches.ShadowPostfix)),
            new PatchSpec(typeof(LODManager), "Register", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix)),
            new PatchSpec(typeof(LODManager), "Deregister", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix)),
            new PatchSpec(typeof(LODManager), "Clear", typeof(MeshLodPatches), postfix: nameof(MeshLodPatches.StructurePostfix)));
        NumericalJobs.Configure(FeatureAvailability.Validate(Feature.NumericalJobs, NumericalJobs.ValidateContracts, logger.LogWarning));
        // Both modules need the same Update prefix. Either can work alone.
        if (PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.ParticleUpdate,
            new PatchSpec(typeof(GeneralParticles), "Update", typeof(GhostPatches),
                prefix: nameof(GhostPatches.ParticleUpdatePrefix))))
        {
            PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.ParticlePool,
                new PatchSpec(typeof(GeneralParticles), "DoAwake", typeof(ParticlePoolRuntime), postfix: nameof(ParticlePoolRuntime.AwakePostfix), preflight: ParticlePoolRuntime.Prepare),
                new PatchSpec(typeof(GeneralParticles), "FreeParticle", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
                new PatchSpec(typeof(GeneralParticles), "SpawnParticle", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
                new PatchSpec(typeof(GeneralParticles), "DoReset", typeof(ParticlePoolRuntime), transpiler: nameof(ParticlePoolRuntime.QueueTranspiler)),
                new PatchSpec(typeof(GeneralParticles), "OnDestroy", typeof(ParticlePoolRuntime), prefix: nameof(ParticlePoolRuntime.DestroyPrefix)));
            PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Particles,
                new PatchSpec(typeof(GeneralParticles), "Awake", typeof(GhostPatches),
                    prefix: nameof(GhostPatches.ParticleAwakePrefix), preflight: GhostRuntime.PrepareParticles),
                new PatchSpec(typeof(UnityParticlesBridge), "Start", typeof(GhostPatches),
                    postfix: nameof(GhostPatches.BridgeStartPostfix)),
                new PatchSpec(typeof(UnityParticleCustomEmitter), "Start", typeof(GhostPatches),
                    postfix: nameof(GhostPatches.EmitterStartPostfix)),
                new PatchSpec(typeof(UnityParticleCustomEmitter), nameof(UnityParticleCustomEmitter.SetEmitting), typeof(GhostPatches),
                    prefix: nameof(GhostPatches.EmitterSetPrefix), postfix: nameof(GhostPatches.EmitterSetPostfix)));
        }
        ThumbnailRuntime.Configure(PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Thumbnails,
            new PatchSpec(typeof(ThumbnailManager), "GetLevelThumbnailAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.LevelPrefix)),
            new PatchSpec(typeof(ThumbnailManager), "TryGetLevelThumbnail", typeof(ThumbnailRuntime), postfix: nameof(ThumbnailRuntime.CacheLookupPostfix)),
            new PatchSpec(typeof(ThumbnailManager), "GetWorkshopTextureAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.WorkshopPrefix)),
            new PatchSpec(typeof(ThumbnailManager), "EvictLeastRecentlyUsedThumbnail", typeof(ThumbnailRuntime),
                prefix: nameof(ThumbnailRuntime.EvictPrefix), fieldTypes: new[] { ThumbnailRuntime.CachedType }, preflight: ThumbnailRuntime.Prepare),
            new PatchSpec(typeof(SelectNextLevelMenu), "ReloadImages", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.ReloadPrefix)),
            new PatchSpec(typeof(SelectNextLevelMenu), "LoadImageAsync", typeof(ThumbnailRuntime), prefix: nameof(ThumbnailRuntime.ImagePrefix)),
            new PatchSpec(typeof(SelectNextLevelMenu), "Begin", typeof(ThumbnailPatches), transpiler: nameof(ThumbnailPatches.BeginTranspiler))));

        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Boot,
            new PatchSpec(typeof(LoadIntroScene2), "StartAsyncLoad", typeof(BootLoadingPatch),
                postfix: nameof(BootLoadingPatch.Postfix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Intro,
            new PatchSpec(typeof(GameLoader), "AnimateTheWhite", typeof(SkipIntroPatch),
                prefix: nameof(SkipIntroPatch.Prefix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Ragdolls,
            new PatchSpec(typeof(FakeRagdollManagerOnline), nameof(FakeRagdollManagerOnline.DoSetup), typeof(GhostPatches),
                postfix: nameof(GhostPatches.RagdollSetupPostfix)),
            new PatchSpec(typeof(FakeRagdollManagerOnline), "Update", typeof(GhostPatches),
                prefix: nameof(GhostPatches.RagdollUpdatePrefix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.LightUpdates,
            new PatchSpec(typeof(LightLOD), nameof(LightLOD.SetVolumetricsEnabledDisabled), typeof(LightingPatches),
                prefix: nameof(LightingPatches.SetVolumetricsPrefix), preflight: LightingRuntime.PrepareLights),
            new PatchSpec(typeof(LightLOD), "Update", typeof(LightingPatches),
                prefix: nameof(LightingPatches.LightUpdatePrefix), postfix: nameof(LightingPatches.LightUpdatePostfix), transpiler: nameof(LightingPatches.LightUpdateTranspiler)),
            new PatchSpec(typeof(HXVolumetricListenToSettings), "Update", typeof(LightingPatches),
                prefix: nameof(LightingPatches.HxListenerUpdatePrefix)),
            new PatchSpec(typeof(HXVolumetricListenToSettings), "Start", typeof(LightingPatches),
                postfix: nameof(LightingPatches.HxListenerStartPostfix)));
        if (FeatureAvailability.Available(Feature.LightUpdates))
            PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.LightLimits,
                new PatchSpec(typeof(BlockEdit_CustomLight), "Awake", typeof(LightingPatches),
                    postfix: nameof(LightingPatches.CustomLightAwakePostfix)),
                new PatchSpec(typeof(BlockEdit_CustomLight), "UpdateLight", typeof(LightingPatches),
                    postfix: nameof(LightingPatches.CustomLightChangedPostfix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Lamps,
            new PatchSpec(typeof(LampBrightness), "Awake", typeof(LightingPatches),
                postfix: nameof(LightingPatches.LampAwakePostfix)),
            new PatchSpec(typeof(LampBrightness), nameof(LampBrightness.SkyboxChanged), typeof(LightingPatches),
                postfix: nameof(LightingPatches.LampSkyboxPostfix)));
        if (FeatureAvailability.Available(Feature.LightUpdates))
            PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.LogicLights,
                new PatchSpec(typeof(LogicScript_DynamicLight), "EarlyResolveInputs_ActiveAndGameplay", typeof(LightingPatches),
                    prefix: nameof(LightingPatches.LogicLightPrefix)),
                new PatchSpec(typeof(LogicScript_DynamicLight), nameof(LogicScript_DynamicLight.DrawBlock), typeof(LightingPatches),
                    postfix: nameof(LightingPatches.LogicInvalidatePostfix)),
                new PatchSpec(typeof(LogicScript_DynamicLight), nameof(LogicScript_DynamicLight.Restart), typeof(LightingPatches),
                    postfix: nameof(LightingPatches.LogicInvalidatePostfix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Reflections,
            new PatchSpec(typeof(SkyboxManager), nameof(SkyboxManager.SetRealtimeReflectionProbePosition), typeof(ReflectionPatches),
                prefix: nameof(ReflectionPatches.SetRealtimePositionPrefix), preflight: ReflectionRuntime.Prepare),
            new PatchSpec(typeof(SkyboxManager), nameof(SkyboxManager.SetToSkybox), typeof(ReflectionPatches),
                postfix: nameof(ReflectionPatches.SetToSkyboxPostfix), transpiler: nameof(ReflectionPatches.SetToSkyboxTranspiler)),
            new PatchSpec(typeof(SetupCar), nameof(SetupCar.DoCarSetupSingleplayer), typeof(ReflectionPatches),
                postfix: nameof(ReflectionPatches.LocalCarSetupPostfix)),
            new PatchSpec(typeof(SetupCar), nameof(SetupCar.DoCarSetup), typeof(ReflectionPatches),
                postfix: nameof(ReflectionPatches.LocalCarSetupPostfix)),
            new PatchSpec(typeof(NetworkedZeepkistGhost), "Start", typeof(ReflectionPatches),
                postfix: nameof(ReflectionPatches.GhostStartPostfix)),
            new PatchSpec(typeof(SetupModelCar), nameof(SetupModelCar.DoCarSetup), typeof(ReflectionPatches),
                postfix: nameof(ReflectionPatches.ModelCarSetupPostfix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Fades,
            new PatchSpec(typeof(NetworkedZeepkistGhost), "UpdateGhostModel", typeof(GhostPatches),
                prefix: nameof(GhostPatches.GhostModelSetupPrefix)),
            new PatchSpec(typeof(FadeGhostModel), "DoSetup", typeof(GhostPatches),
                prefix: nameof(GhostPatches.FadeSetupPrefix), postfix: nameof(GhostPatches.FadeSetupPostfix)),
            new PatchSpec(typeof(FadeGhostModel), "Update", typeof(GhostPatches), prefix: nameof(GhostPatches.FadeUpdatePrefix)));
        PatchModuleInstaller.Install(harmony, logger.LogWarning, Feature.Wheels,
            new PatchSpec(typeof(Ghost_AnimateWheel_v16), "Start", typeof(RemoteWheelJobs), postfix: nameof(RemoteWheelJobs.StartPostfix), preflight: GhostRuntime.PrepareWheels),
            new PatchSpec(typeof(Ghost_AnimateWheel_v16), "Update", typeof(GhostPatches), prefix: nameof(GhostPatches.WheelUpdatePrefix)));
        RemoteWheelJobs.Configure(FeatureAvailability.Available(Feature.Wheels) &&
            FeatureAvailability.Validate(Feature.WheelJobs, RemoteWheelJobs.ValidateEngine, logger.LogWarning));
    }
}
