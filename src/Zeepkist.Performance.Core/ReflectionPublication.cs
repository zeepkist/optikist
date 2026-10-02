namespace ZeepCentraal.Optikist;

// Publish texture and capture origin together, only after Unity finishes filtering all mip levels.
public sealed class ReflectionPublication
{
    public bool Pending { get; private set; }
    public int Front { get; private set; } = -1;
    public int Back => Front == 0 ? 1 : 0;
    public float X { get; private set; }
    public float Y { get; private set; }
    public float Z { get; private set; }
    public double StartedAt { get; private set; }
    public double LatencyMs { get; private set; }
    private float _x, _y, _z;
    public bool Begin(float x, float y, float z, double now)
    {
        if (Pending) return false;
        _x = x; _y = y; _z = z; StartedAt = now; Pending = true;
        return true;
    }
    public bool Complete(bool finished, double now)
    {
        if (!Pending || !finished) return false;
        Front = Back; X = _x; Y = _y; Z = _z;
        LatencyMs = System.Math.Max(0, (now - StartedAt) * 1000);
        Pending = false;
        return true;
    }
    public void Cancel() => Pending = false;
}

public sealed class ReflectionLatencyBudget
{
    private ulong _lastTimestamp;
    private int _safeSamples;
    private double _lastValidTime = double.NegativeInfinity;
    private double _blockedUntil;
    public void Observe(ulong timestamp, double gpuMs, double budgetMs, double now)
    {
        if (timestamp == 0 || timestamp == _lastTimestamp) return;
        _lastTimestamp = timestamp;
        if (double.IsNaN(gpuMs) || double.IsInfinity(gpuMs) || gpuMs <= 0 ||
            double.IsNaN(budgetMs) || double.IsInfinity(budgetMs) || budgetMs <= 0) { _safeSamples = 0; return; }
        if (now - _lastValidTime > 0.25) _safeSamples = 0;
        _lastValidTime = now;
        if (gpuMs > budgetMs) { _safeSamples = 0; _blockedUntil = now + 2; }
        else if (now >= _blockedUntil && _safeSamples < 30) _safeSamples++;
    }
    public bool AllowsImmediateCapture(double now) => _safeSamples >= 30 && now - _lastValidTime <= 0.25 && now >= _blockedUntil;
}
