using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public readonly struct DxrPoint
{
    public DxrPoint(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public float X { get; }
    public float Y { get; }
    public float Z { get; }

    public float DistanceSquared(DxrPoint other)
    {
        float x = X - other.X;
        float y = Y - other.Y;
        float z = Z - other.Z;
        return (x * x) + (y * y) + (z * z);
    }
}

public sealed class DxrRecenterScheduler
{
    private readonly double _minimumIntervalSeconds;
    private DxrPoint _center;
    private double _lastBuildTime;

    public DxrRecenterScheduler(double minimumIntervalSeconds = 2d)
    {
        _minimumIntervalSeconds = Math.Max(0d, minimumIntervalSeconds);
    }

    public bool HasCenter { get; private set; }

    public bool ShouldRecenter(DxrPoint cameraPosition, float threshold, double now)
    {
        if (!HasCenter)
            return true;
        if (now - _lastBuildTime < _minimumIntervalSeconds)
            return false;
        return _center.DistanceSquared(cameraPosition) >= threshold * threshold;
    }

    public void MarkBuilt(DxrPoint center, double now)
    {
        _center = center;
        _lastBuildTime = now;
        HasCenter = true;
    }

    public void Reset()
    {
        HasCenter = false;
        _lastBuildTime = 0d;
    }
}
