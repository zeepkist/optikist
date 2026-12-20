using System;

namespace ZeepCentraal.Optikist;

public enum QualityPreset { Manual, Conservative, Balanced, Aggressive }

// Effective quality is transient. Never write a reduced value back to the player's settings.
public sealed class AdaptiveQuality
{
    private const double Timeout = 0.5;
    private readonly double[] _window = new double[16];
    private int _next, _count;
    private double _sum, _pressure, _headroom, _lastTime;
    private ulong _timestamp;
    public int Level { get; private set; }

    public void Reset()
    {
        Level = _next = _count = 0;
        _sum = _pressure = _headroom = _lastTime = 0;
        _timestamp = 0;
    }

    public void Observe(QualityPreset preset, int targetFps, double now, ulong timestamp, double gpuMs, double frameMs)
    {
        if (preset < QualityPreset.Conservative || preset > QualityPreset.Aggressive || targetFps <= 0)
        {
            Reset();
            return;
        }
        Level = Math.Min(Level, (int)preset);
        if (now < _lastTime || now - _lastTime > Timeout)
        {
            bool stale = timestamp == _timestamp;
            Reset();
            if (stale) return;
        }
        if (timestamp == 0 || timestamp == _timestamp || !(gpuMs > 0 && gpuMs < 500 && frameMs > 0 && frameMs < 500))
            return;

        double dt = _count == 0 ? 0 : Math.Min(0.1, now - _lastTime);
        _lastTime = now;
        _timestamp = timestamp;
        double budget = 1000.0 / targetFps;
        // Bound the effect of one long frame. A CPU stall alone cannot lower quality.
        if (_count == _window.Length) _sum -= _window[_next];
        else _count++;
        double sample = Math.Min(2, gpuMs / budget);
        _window[_next] = sample;
        _sum += sample;
        _next = (_next + 1) % _window.Length;
        if (_count < _window.Length) return;

        double average = _sum / _count;
        _pressure = average > 1.05 && gpuMs >= frameMs * 0.75 ? _pressure + dt : 0;
        _headroom = average < 0.82 ? _headroom + dt : 0;
        if (_pressure >= 0.75 && Level < (int)preset)
        {
            Level++;
            _pressure = 0;
        }
        else if (_headroom >= 3 && Level > 0)
        {
            Level--;
            _headroom = 0;
        }
    }

    public int ProbeRate(int manualRate)
        => Math.Max(1, (manualRate * (4 - Level) + 3) / 4);

    // Distance to the nearest edge of the light volume, not the emitter.
    public bool KeepShadow(float metres, bool previouslyVisible)
        => Level < 2 || metres <= (Level == 2 ? 80 : 40) + (previouslyVisible ? 10 : 0);
    public bool KeepVolume(float metres, bool previouslyVisible)
        => Level < 3 || metres <= 80 + (previouslyVisible ? 10 : 0);
}
