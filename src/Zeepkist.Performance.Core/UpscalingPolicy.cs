using System;

namespace ZeepCentraal.Optikist
{

public enum Upscaler { Off, Fsr31, Dlss, XeSS }
public enum UpscalingQuality { Quality, Balanced, Performance }
public enum UpscalingGraphicsApi { Unsupported, Direct3D11, Direct3D12 }
public enum UpscalingOwner { Optikist, Raykist }

[Flags]
public enum UpscalingResetReason
{
    None = 0, FirstFrame = 1, CameraChanged = 2, Discontinuity = 4,
    ResolutionChanged = 8, BackendChanged = 16, QualityChanged = 32,
    SceneChanged = 64, ResourcesRecreated = 128,
}

/// <summary>Hardware eligibility is not SDK initialization or validation success.</summary>
public static class UpscalingPolicy
{
    public const int ContractVersion = 1;
    public const string MinimumOptikistVersion = "1.6.0";

    public static UpscalingOwner RequiredOwner(UpscalingGraphicsApi api)
    {
        if (api == UpscalingGraphicsApi.Direct3D11) return UpscalingOwner.Optikist;
        if (api == UpscalingGraphicsApi.Direct3D12) return UpscalingOwner.Raykist;
        throw new ArgumentOutOfRangeException(nameof(api));
    }

    public static string EligibilityFailure(Upscaler backend, UpscalingGraphicsApi api,
        int vendorId, bool computeSupported)
    {
        if (backend == Upscaler.Off) return "Upscaling is off.";
        if (!Enum.IsDefined(typeof(Upscaler), backend)) return "Unknown upscaler.";
        if (api != UpscalingGraphicsApi.Direct3D11 && api != UpscalingGraphicsApi.Direct3D12)
            return "Only Direct3D11 and Direct3D12 are supported.";
        if (!computeSupported) return "Compute shaders are unavailable.";
        if (backend == Upscaler.Dlss && vendorId != 0x10de)
            return "DLSS requires an SDK-supported NVIDIA RTX GPU.";
        if (backend == Upscaler.XeSS && api == UpscalingGraphicsApi.Direct3D11 && vendorId != 0x8086)
            return "XeSS Direct3D11 supports Intel hardware only.";
        return string.Empty;
    }

    // FSR ratios only. DLSS/XeSS must query their SDK for optimal dimensions.
    public static double FsrScale(UpscalingQuality quality)
    {
        switch (quality)
        {
            case UpscalingQuality.Quality: return 1.5;
            case UpscalingQuality.Balanced: return 1.7;
            case UpscalingQuality.Performance: return 2.0;
            default: throw new ArgumentOutOfRangeException(nameof(quality));
        }
    }

    public static float Halton(int sample, int radix)
    {
        if (sample < 0 || radix < 2) throw new ArgumentOutOfRangeException();
        float result = 0f, fraction = 1f;
        while (sample > 0)
        {
            fraction /= radix;
            result += fraction * (sample % radix);
            sample /= radix;
        }
        return result;
    }

    // Conservative fallback for alt-tab/stalls and large camera cuts. Explicit
    // respawn/teleport/scene notifications remain necessary for smaller jumps.
    public static bool IsCameraDiscontinuity(double elapsedSeconds, double distanceSquared, double angleDegrees)
    {
        if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) ||
            double.IsNaN(distanceSquared) || double.IsInfinity(distanceSquared) ||
            double.IsNaN(angleDegrees) || double.IsInfinity(angleDegrees) ||
            elapsedSeconds < 0 || distanceSquared < 0 || angleDegrees < 0)
            return true;
        return elapsedSeconds > .5 || distanceSquared > 25 * 25 || angleDegrees > 45;
    }
}

public readonly struct UpscalingHistoryKey
{
    public readonly int CameraId, SceneGeneration, Width, Height;
    public readonly Upscaler Backend;
    public readonly UpscalingQuality Quality;
    public UpscalingHistoryKey(int cameraId, int sceneGeneration, int width, int height,
        Upscaler backend, UpscalingQuality quality)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        CameraId = cameraId; SceneGeneration = sceneGeneration; Width = width; Height = height;
        Backend = backend; Quality = quality;
    }

    public UpscalingResetReason Compare(UpscalingHistoryKey previous)
    {
        var reason = UpscalingResetReason.None;
        if (CameraId != previous.CameraId) reason |= UpscalingResetReason.CameraChanged;
        if (SceneGeneration != previous.SceneGeneration) reason |= UpscalingResetReason.SceneChanged;
        if (Width != previous.Width || Height != previous.Height) reason |= UpscalingResetReason.ResolutionChanged;
        if (Backend != previous.Backend) reason |= UpscalingResetReason.BackendChanged;
        if (Quality != previous.Quality) reason |= UpscalingResetReason.QualityChanged;
        return reason;
    }
}
}
