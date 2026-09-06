using System;
using System.Globalization;

namespace ZeepCentraal.ZeepkistPerformance;

public static class PerformanceSettingPresets
{
    public static readonly float[] WheelDistances = { 16, 32, 64, 80, 128 };
    public static readonly string[] WheelDistanceLabels = { "Performance", "Balanced", "High", "Very High", "Extreme" };
    public static readonly int[] WheelIntervals = { 30, 15, 4, 2 };
    public static readonly string[] WheelIntervalLabels = { "Performance", "Balanced", "High", "Very High" };
    public static readonly int[] ShadowFaces = { 6, 12, 18, 32 };
    public static readonly string[] ShadowFaceLabels = { "Performance", "Balanced", "High", "Extreme" };

    public static string Label<T>(T value, T[] values, string[] labels)
    {
        if (values.Length != labels.Length) throw new ArgumentException("Preset labels must match values.");
        int index = Array.IndexOf(values, value);
        return (index < 0 ? "Custom" : labels[index]) + " (" +
            Convert.ToString(value, CultureInfo.InvariantCulture) + ")";
    }
}
