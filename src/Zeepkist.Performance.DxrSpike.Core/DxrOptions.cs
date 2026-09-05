using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public enum DxrDebugView
{
    Composite,
    DxrOnly,
    HitMask,
    ShadowVisibility,
    Volumetrics,
    DynamicGeometry,
    VolumetricDensity,
    VolumetricScattering,
    VolumetricTransmittance,
    VolumetricLightSelection,
    GodrayVisibility,
    HxFallbackReason,
    GlobalIllumination,
}

public sealed class DxrOptions
{
    private static readonly float[] SupportedRenderScales = { 0.25f, 0.5f, 1f };

    public bool Enabled { get; set; }
    public bool EnableReflections { get; set; } = true;
    public bool IncludeRacerGeometry { get; set; } = true;
    public bool IncludeDynamicObjects { get; set; } = true;
    public int MaxReflectedRemoteRacers { get; set; } = 8;
    public int MaxDynamicRenderers { get; set; } = 512;
    public int MaxDynamicTriangles { get; set; } = 1_000_000;
    public bool EnableDxrSunShadows { get; set; }
    public bool EnableDxrLocalShadows { get; set; }
    public float ShadowRenderScale { get; set; } = 0.5f;
    public int MaxLocalShadowLights { get; set; } = 4;
    public bool EnableDxrVolumetricLighting { get; set; }
    public float VolumetricRenderScale { get; set; } = 0.5f;
    public int MaxVolumetricLocalLights { get; set; } = 8;
    public bool EnableDxrGlobalIllumination { get; set; }
    public int GiProbeCountX { get; set; } = 16;
    public int GiProbeCountY { get; set; } = 8;
    public int GiProbeCountZ { get; set; } = 16;
    public float GiProbeSpacing { get; set; } = 8f;
    public int GiRaysPerProbe { get; set; } = 64;
    public int GiProbesPerFrame { get; set; } = 256;
    public int MaxGiLocalLights { get; set; } = 8;
    public float GiMaxRayDistance { get; set; } = 64f;
    public float GiIntensity { get; set; } = 1f;
    public float GiHysteresis { get; set; } = 0.97f;
    public float GiNormalBias { get; set; } = 0.2f;
    public float GiViewBias { get; set; } = 0.1f;
    public bool ReplaceAmbientLighting { get; set; } = true;
    public float RenderScale { get; set; } = 0.5f;
    public float MaxRayDistance { get; set; } = 64f;
    public float SmoothnessThreshold { get; set; } = 0.8f;
    public float GeometryRadius { get; set; } = 128f;
    public float GeometryRecenterDistance { get; set; } = 32f;
    public int MaxTracedTriangles { get; set; } = 2_000_000;
    public bool ReplaceRealtimeProbe { get; set; } = true;
    public DxrDebugView DebugView { get; set; } = DxrDebugView.Composite;
    public bool DiagnosticLogging { get; set; } = true;

    public bool AnyFeatureEnabled =>
        EnableReflections ||
        EnableDxrSunShadows ||
        EnableDxrLocalShadows ||
        EnableDxrVolumetricLighting ||
        EnableDxrGlobalIllumination;

    public void Normalize()
    {
        ReplaceRealtimeProbe = true;
        RenderScale = ClosestRenderScale(RenderScale);
        ShadowRenderScale = ClosestRenderScale(ShadowRenderScale);
        VolumetricRenderScale = ClosestRenderScale(VolumetricRenderScale);
        MaxRayDistance = Clamp(MaxRayDistance, 8f, 256f);
        SmoothnessThreshold = Clamp(SmoothnessThreshold, 0.5f, 1f);
        GeometryRadius = Clamp(GeometryRadius, 32f, 512f);
        GeometryRecenterDistance = Clamp(GeometryRecenterDistance, 8f, Math.Min(128f, GeometryRadius * 0.5f));
        MaxTracedTriangles = Math.Max(100_000, Math.Min(10_000_000, MaxTracedTriangles));
        MaxReflectedRemoteRacers = Math.Max(0, Math.Min(63, MaxReflectedRemoteRacers));
        MaxDynamicRenderers = Math.Max(0, Math.Min(4096, MaxDynamicRenderers));
        MaxDynamicTriangles = Math.Max(0, Math.Min(10_000_000, MaxDynamicTriangles));
        MaxLocalShadowLights = Math.Max(0, Math.Min(16, MaxLocalShadowLights));
        MaxVolumetricLocalLights = Math.Max(0, Math.Min(32, MaxVolumetricLocalLights));
        GiProbeCountX = Math.Max(4, Math.Min(32, GiProbeCountX));
        GiProbeCountY = Math.Max(2, Math.Min(16, GiProbeCountY));
        GiProbeCountZ = Math.Max(4, Math.Min(32, GiProbeCountZ));
        GiProbeSpacing = Clamp(GiProbeSpacing, 2f, 32f);
        GiRaysPerProbe = Math.Max(16, Math.Min(256, GiRaysPerProbe));
        int totalGiProbes = GiProbeCountX * GiProbeCountY * GiProbeCountZ;
        GiProbesPerFrame = Math.Max(1, Math.Min(totalGiProbes, GiProbesPerFrame));
        MaxGiLocalLights = Math.Max(0, Math.Min(16, MaxGiLocalLights));
        GiMaxRayDistance = Clamp(GiMaxRayDistance, GiProbeSpacing, 256f);
        GiIntensity = Clamp(GiIntensity, 0f, 4f);
        GiHysteresis = Clamp(GiHysteresis, 0f, 0.99f);
        GiNormalBias = Clamp(GiNormalBias, 0f, 2f);
        GiViewBias = Clamp(GiViewBias, 0f, 2f);
    }

    public static bool TryParseDebugView(string value, out DxrDebugView view)
        => Enum.TryParse(value.Replace(" ", string.Empty), true, out view);

    private static float ClosestRenderScale(float value)
    {
        float closest = SupportedRenderScales[0];
        float closestDistance = Math.Abs(value - closest);
        for (int index = 1; index < SupportedRenderScales.Length; index++)
        {
            float distance = Math.Abs(value - SupportedRenderScales[index]);
            if (distance < closestDistance)
            {
                closest = SupportedRenderScales[index];
                closestDistance = distance;
            }
        }

        return closest;
    }

    private static float Clamp(float value, float minimum, float maximum)
        => Math.Max(minimum, Math.Min(maximum, value));
}
