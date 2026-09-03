using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public enum DxrDebugView
{
    Composite,
    DxrOnly,
    HitMask,
}

public sealed class DxrOptions
{
    private static readonly float[] SupportedRenderScales = { 0.25f, 0.5f, 1f };

    public bool Enabled { get; set; }
    public float RenderScale { get; set; } = 0.5f;
    public float MaxRayDistance { get; set; } = 64f;
    public float SmoothnessThreshold { get; set; } = 0.8f;
    public float GeometryRadius { get; set; } = 128f;
    public float GeometryRecenterDistance { get; set; } = 32f;
    public int MaxTracedTriangles { get; set; } = 2_000_000;
    public bool ReplaceRealtimeProbe { get; set; } = true;
    public DxrDebugView DebugView { get; set; } = DxrDebugView.Composite;
    public bool DiagnosticLogging { get; set; } = true;

    public void Normalize()
    {
        RenderScale = ClosestRenderScale(RenderScale);
        MaxRayDistance = Clamp(MaxRayDistance, 8f, 256f);
        SmoothnessThreshold = Clamp(SmoothnessThreshold, 0.5f, 1f);
        GeometryRadius = Clamp(GeometryRadius, 32f, 512f);
        GeometryRecenterDistance = Clamp(GeometryRecenterDistance, 8f, Math.Min(128f, GeometryRadius * 0.5f));
        MaxTracedTriangles = Math.Max(100_000, Math.Min(10_000_000, MaxTracedTriangles));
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
