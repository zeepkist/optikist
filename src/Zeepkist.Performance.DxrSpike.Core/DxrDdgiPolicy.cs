using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public readonly struct DxrDdgiLayout : IEquatable<DxrDdgiLayout>
{
    public const int TexelsPerProbe = 8;

    public DxrDdgiLayout(
        int probeCountX,
        int probeCountY,
        int probeCountZ,
        int raysPerProbe,
        int probesPerFrame,
        float probeSpacing)
    {
        ProbeCountX = probeCountX;
        ProbeCountY = probeCountY;
        ProbeCountZ = probeCountZ;
        RaysPerProbe = raysPerProbe;
        ProbesPerFrame = probesPerFrame;
        ProbeSpacing = probeSpacing;
    }

    public int ProbeCountX { get; }
    public int ProbeCountY { get; }
    public int ProbeCountZ { get; }
    public int RaysPerProbe { get; }
    public int ProbesPerFrame { get; }
    public float ProbeSpacing { get; }
    public int TotalProbes => ProbeCountX * ProbeCountY * ProbeCountZ;
    public int AtlasWidth => ProbeCountX * TexelsPerProbe;
    public int AtlasHeight => ProbeCountZ * TexelsPerProbe;

    public bool Equals(DxrDdgiLayout other)
        => ProbeCountX == other.ProbeCountX &&
           ProbeCountY == other.ProbeCountY &&
           ProbeCountZ == other.ProbeCountZ &&
           RaysPerProbe == other.RaysPerProbe &&
           ProbesPerFrame == other.ProbesPerFrame &&
           ProbeSpacing.Equals(other.ProbeSpacing);

    public override bool Equals(object? obj) => obj is DxrDdgiLayout other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = ProbeCountX;
            hash = hash * 397 ^ ProbeCountY;
            hash = hash * 397 ^ ProbeCountZ;
            hash = hash * 397 ^ RaysPerProbe;
            hash = hash * 397 ^ ProbesPerFrame;
            return hash * 397 ^ ProbeSpacing.GetHashCode();
        }
    }

    public static bool operator ==(DxrDdgiLayout left, DxrDdgiLayout right) => left.Equals(right);
    public static bool operator !=(DxrDdgiLayout left, DxrDdgiLayout right) => !left.Equals(right);
}

public readonly struct DxrDdgiBatch
{
    public DxrDdgiBatch(int startProbe, int probeCount, bool completesFirstSweep)
    {
        StartProbe = startProbe;
        ProbeCount = probeCount;
        CompletesFirstSweep = completesFirstSweep;
    }

    public int StartProbe { get; }
    public int ProbeCount { get; }
    public bool CompletesFirstSweep { get; }
}

public sealed class DxrDdgiUpdateScheduler
{
    private int _nextProbe;
    private bool _completedSweep;

    public DxrDdgiBatch Next(int totalProbes, int probesPerFrame)
    {
        totalProbes = Math.Max(1, totalProbes);
        probesPerFrame = Math.Max(1, Math.Min(totalProbes, probesPerFrame));
        if (_nextProbe >= totalProbes)
            _nextProbe = 0;

        int count = Math.Min(probesPerFrame, totalProbes - _nextProbe);
        int start = _nextProbe;
        _nextProbe += count;
        bool completedNow = _nextProbe == totalProbes;
        bool completesFirstSweep = completedNow && !_completedSweep;
        if (completedNow)
        {
            _nextProbe = 0;
            _completedSweep = true;
        }

        return new DxrDdgiBatch(start, count, completesFirstSweep);
    }

    public void Reset()
    {
        _nextProbe = 0;
        _completedSweep = false;
    }
}

public static class DxrDdgiPolicy
{
    public static DxrDdgiLayout Layout(DxrOptions options)
        => new DxrDdgiLayout(
            options.GiProbeCountX,
            options.GiProbeCountY,
            options.GiProbeCountZ,
            options.GiRaysPerProbe,
            options.GiProbesPerFrame,
            options.GiProbeSpacing);

    public static DxrPoint SnapOrigin(DxrPoint camera, DxrDdgiLayout layout)
    {
        float halfX = (layout.ProbeCountX - 1) * layout.ProbeSpacing * 0.5f;
        float halfY = (layout.ProbeCountY - 1) * layout.ProbeSpacing * 0.5f;
        float halfZ = (layout.ProbeCountZ - 1) * layout.ProbeSpacing * 0.5f;
        return new DxrPoint(
            Snap(camera.X - halfX, layout.ProbeSpacing),
            Snap(camera.Y - halfY, layout.ProbeSpacing),
            Snap(camera.Z - halfZ, layout.ProbeSpacing));
    }

    public static bool SameOrigin(DxrPoint left, DxrPoint right)
        => left.X.Equals(right.X) && left.Y.Equals(right.Y) && left.Z.Equals(right.Z);

    private static float Snap(float value, float spacing)
        => (float)Math.Floor(value / spacing) * spacing;
}
