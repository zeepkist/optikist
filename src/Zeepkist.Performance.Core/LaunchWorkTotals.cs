using System;

namespace ZeepCentraal.Optikist;

public sealed class LaunchWorkTotals
{
    public int Count { get; private set; }
    public double TotalMilliseconds { get; private set; }
    public double MaximumMilliseconds { get; private set; }
    public void Observe(bool launchActive, double milliseconds)
    {
        if (!launchActive || double.IsNaN(milliseconds) || double.IsInfinity(milliseconds) || milliseconds < 0) return;
        Count++;
        TotalMilliseconds += milliseconds;
        MaximumMilliseconds = Math.Max(MaximumMilliseconds, milliseconds);
    }
}
