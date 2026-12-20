using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

internal enum Feature
{
    Fan, Materials, MeshLod, NumericalJobs, ParticlePool, Thumbnails, Boot, Intro,
    ParticleUpdate, Particles, Ragdolls, LightUpdates, LightLimits, Lamps, LogicLights, Reflections,
    Fades, Wheels, WheelJobs, Recording, Hierarchy, PlayerHints, SliderCorners, Adaptive
}

// Compatibility is specific to this installation attempt. Never overwrite player preferences.
internal static class FeatureAvailability
{
    private static readonly HashSet<Feature> Failed = new HashSet<Feature>();

    public static void Reset() => Failed.Clear();

    public static bool Available(Feature feature)
    {
        if ((feature == Feature.Particles || feature == Feature.ParticlePool) && Failed.Contains(Feature.ParticleUpdate))
            return false;
        if (feature == Feature.LightLimits || feature == Feature.LogicLights)
            return !Failed.Contains(Feature.LightUpdates) && !Failed.Contains(feature);
        if (feature == Feature.WheelJobs && Failed.Contains(Feature.Wheels)) return false;
        return !Failed.Contains(feature);
    }

    public static bool Validate(Feature feature, Action prepare, Action<string> warn)
    {
        if (!Available(feature)) return false;
        try { prepare(); return true; }
        catch (Exception error)
        {
            Disable(feature, error, warn);
            return false;
        }
    }

    public static void Disable(Feature feature, Exception error, Action<string> warn)
    {
        if (Failed.Add(feature))
            warn($"Optikist disabled {feature}. Using game behavior. {error.Message}");
    }
}
