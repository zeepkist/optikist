using System;

namespace ZeepCentraal.Optikist;

[Serializable]
public sealed class PerformanceOptions
{
    public const int InternalLevelLoadBudgetMs = 50;
    public const int InternalMeshBuildBudgetMs = 50;
    public bool Enabled = true;
    public bool EnableThreadedMeshPreparation = true;
    public bool EnableNumericalJobs = true;
    public bool EnableRemoteWheelJobs = true;
    public bool EnableSelectedLevelPreparation = true;
    public bool EnableThumbnailOptimization = true;
    public bool EnableParticlePoolOptimization = true;
    public bool EnableLightSelectionOptimization = true;
    public bool EnableMeshLodOptimization = true;
    public bool EnableMaterialLifetime = true;
    public bool EnableReceivedLevelBuilder = true;
    public bool EnableFanScratch = true;

    public bool EnableFastGameLoad = true;
    public bool SkipIntro = true;
    public bool EnableLevelLoadBatching = true;
    public int LevelLoadBudgetMs = InternalLevelLoadBudgetMs;

    // Legacy configuration compatibility; V18 owns allocation-free interpolation.
    public bool EnableInterpolationPooling = true;
    public bool EnableFadeMaterialCaching = true;
    public bool EnableDisabledParticleSuspension = true;
    public bool EnableDisabledRagdollSuspension = true;

    public bool EnableVolumetricStateSync = true;
    public bool EnableInactiveVolumetricLightSuspension = true;
    public bool EnableIdleLampWatcherSuspension = true;
    public bool EnableLogicLightChangeDetection = true;
    public bool EnableCustomLightBudget = true;
    public int MaxCustomDirectLights = 48;
    public int MaxCustomVolumetricLights = 12;
    public int CustomLightShadowFaceBudget = 12;

    public bool EnableReflectionStateGuards = true;
    public bool EnableOwnedCubemapCleanup = true;
    public int ReflectedSkyCubemapResolution = 2048;

    public bool EnableDistantWheelPhysicsLod;
    public float WheelPhysicsLodStartDistance = 32f;
    public int DistantWheelRaycastInterval = 4;
    public bool EnableRealtimeProbeThrottling = true;
    public int RealtimeProbeUpdatesPerSecond = 60;
    public float RealtimeProbeMovementThreshold = 1f;
    public bool EnableScriptedProbeTimeSlicing = true;
    public bool EnableCameraOriginRacerReflections = true;
    public bool EnableLowLatencyReflections;
    public float ReflectionGpuFrameBudgetMs = 8f;
    public bool EnableScreenSpaceReflections;
    public bool EnablePlanarReflections;
    public bool EnableStaticLevelMeshCombining;
    public int StaticMeshCombineChunkSize = 64;
    public int StaticMeshCombineBuildBudgetMs = InternalMeshBuildBudgetMs;
    public int StaticMeshCombineMinRenderers = 4;
    public bool EnableLightLodScheduler = true;
    public int LightLodIntervalFrames = 4;

    public bool LogStartupSummary;
    public bool VanillaBenchmarkMode;
    public bool EnableGameplayRecording;
    public int MeasurementWarmupSeconds = 10;
    public int MeasurementDurationSeconds = 60;
    public GameplayMeasurementScenario MeasurementScenario = GameplayMeasurementScenario.LargeTrack;
    public string MeasurementReplayPath = "";

    public void Normalize()
    {
        LevelLoadBudgetMs = Clamp(LevelLoadBudgetMs, 1, 50);
        WheelPhysicsLodStartDistance = Clamp(WheelPhysicsLodStartDistance, 5f, 500f);
        DistantWheelRaycastInterval = Clamp(DistantWheelRaycastInterval, 2, 30);
        RealtimeProbeUpdatesPerSecond = Clamp(RealtimeProbeUpdatesPerSecond, 1, 60);
        RealtimeProbeMovementThreshold = Clamp(RealtimeProbeMovementThreshold, 0.05f, 100f);
        ReflectionGpuFrameBudgetMs = Clamp(ReflectionGpuFrameBudgetMs, 1f, 33.3f);
        StaticMeshCombineChunkSize = StaticMeshChunkPolicy.NormalizeChunkSize(StaticMeshCombineChunkSize);
        StaticMeshCombineBuildBudgetMs = Clamp(StaticMeshCombineBuildBudgetMs, 1, 50);
        StaticMeshCombineMinRenderers = Clamp(StaticMeshCombineMinRenderers, 2, 64);
        LightLodIntervalFrames = Clamp(LightLodIntervalFrames, 2, 16);
        MaxCustomDirectLights = Clamp(MaxCustomDirectLights, 0, 256);
        MaxCustomVolumetricLights = Clamp(MaxCustomVolumetricLights, 0, 128);
        CustomLightShadowFaceBudget = Clamp(CustomLightShadowFaceBudget, 0, 384);
        MeasurementWarmupSeconds = Clamp(MeasurementWarmupSeconds, 1, 60);
        MeasurementDurationSeconds = Clamp(MeasurementDurationSeconds, 10, 300);

        if (!IsSupportedCubemapResolution(ReflectedSkyCubemapResolution))
            ReflectedSkyCubemapResolution = 2048;
    }

    public static bool IsSupportedCubemapResolution(int value)
        => value >= 256 && value <= 2048 && (value & (value - 1)) == 0;

    private static int Clamp(int value, int minimum, int maximum)
        => Math.Min(maximum, Math.Max(minimum, value));

    private static float Clamp(float value, float minimum, float maximum)
        => Math.Min(maximum, Math.Max(minimum, value));
}
