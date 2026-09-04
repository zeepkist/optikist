using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public readonly struct DxrMaterialInput
{
    public DxrMaterialInput(bool hasTexture, float metallic, float smoothness, float emissionStrength)
    {
        HasTexture = hasTexture;
        Metallic = metallic;
        Smoothness = smoothness;
        EmissionStrength = emissionStrength;
    }

    public bool HasTexture { get; }
    public float Metallic { get; }
    public float Smoothness { get; }
    public float EmissionStrength { get; }
}

public readonly struct DxrMaterialValues
{
    public DxrMaterialValues(bool useTexture, float metallic, float smoothness, float emissionStrength)
    {
        UseTexture = useTexture;
        Metallic = metallic;
        Smoothness = smoothness;
        EmissionStrength = emissionStrength;
    }

    public bool UseTexture { get; }
    public float Metallic { get; }
    public float Smoothness { get; }
    public float EmissionStrength { get; }
}

public static class DxrMaterialPolicy
{
    public static DxrMaterialValues Map(in DxrMaterialInput input)
        => new DxrMaterialValues(
            input.HasTexture,
            Clamp01(input.Metallic),
            Clamp01(input.Smoothness),
            Math.Max(0f, input.EmissionStrength));

    private static float Clamp01(float value) => Math.Max(0f, Math.Min(1f, value));
}

public static class DxrSurfacePolicy
{
    public static DxrSurfaceKind Classify(bool validShader, bool alphaBlend, bool alphaCutout, bool opaque)
    {
        if (!validShader || alphaBlend)
            return DxrSurfaceKind.Unsupported;
        if (alphaCutout)
            return DxrSurfaceKind.Cutout;
        return opaque ? DxrSurfaceKind.Opaque : DxrSurfaceKind.Unsupported;
    }

    public static DxrSurfaceKind ClassifySelectedRacer(
        bool validShader,
        bool alphaCutout)
    {
        if (!validShader)
            return DxrSurfaceKind.Unsupported;
        return alphaCutout ? DxrSurfaceKind.Cutout : DxrSurfaceKind.Opaque;
    }
}

public sealed class DxrOwnedState<T>
{
    private T? _value;

    public bool HasValue { get; private set; }

    public bool TryCapture(T value)
    {
        if (HasValue)
            return false;
        _value = value;
        HasValue = true;
        return true;
    }

    public bool TryRelease(out T value)
    {
        if (!HasValue)
        {
            value = default!;
            return false;
        }

        value = _value!;
        _value = default;
        HasValue = false;
        return true;
    }
}
