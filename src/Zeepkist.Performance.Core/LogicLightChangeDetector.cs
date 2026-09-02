using System;

namespace ZeepCentraal.ZeepkistPerformance;

[Flags]
public enum LogicLightChange
{
    None = 0,
    Range = 1,
    Angle = 2,
    Color = 4,
    Intensity = 8,
    Type = 16,
    Volumetric = 32,
    All = Range | Angle | Color | Intensity | Type | Volumetric,
}

public readonly struct LogicLightSnapshot : IEquatable<LogicLightSnapshot>
{
    public LogicLightSnapshot(long range, long angle, long red, long green, long blue, long intensity, bool spotlight, bool disableVolumetric)
    {
        Range = range;
        Angle = angle;
        Red = red;
        Green = green;
        Blue = blue;
        Intensity = intensity;
        Spotlight = spotlight;
        DisableVolumetric = disableVolumetric;
    }

    public long Range { get; }
    public long Angle { get; }
    public long Red { get; }
    public long Green { get; }
    public long Blue { get; }
    public long Intensity { get; }
    public bool Spotlight { get; }
    public bool DisableVolumetric { get; }

    public LogicLightChange CompareTo(in LogicLightSnapshot previous)
    {
        LogicLightChange result = LogicLightChange.None;
        if (Range != previous.Range)
            result |= LogicLightChange.Range;
        if (Angle != previous.Angle)
            result |= LogicLightChange.Angle;
        if (Red != previous.Red || Green != previous.Green || Blue != previous.Blue)
            result |= LogicLightChange.Color;
        if (Intensity != previous.Intensity)
            result |= LogicLightChange.Intensity;
        if (Spotlight != previous.Spotlight)
            result |= LogicLightChange.Type;
        if (DisableVolumetric != previous.DisableVolumetric)
            result |= LogicLightChange.Volumetric;
        return result;
    }

    public bool Equals(LogicLightSnapshot other) => CompareTo(other) == LogicLightChange.None;
    public override bool Equals(object? obj) => obj is LogicLightSnapshot other && Equals(other);
    public override int GetHashCode() => Range.GetHashCode();
}
