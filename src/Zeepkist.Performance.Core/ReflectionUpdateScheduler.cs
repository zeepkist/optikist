using System;

namespace ZeepCentraal.Optikist;

public sealed class ReflectionUpdateScheduler
{
    private bool _hasRendered;
    private double _lastRenderTime;
    private float _lastX;
    private float _lastY;
    private float _lastZ;

    public bool ShouldRender(
        double now,
        float x,
        float y,
        float z,
        int updatesPerSecond,
        float movementThreshold,
        bool force,
        bool previousRenderFinished,
        bool limitMovement = false)
    {
        if (!previousRenderFinished)
            return false;

        if (!_hasRendered || force)
            return true;

        float dx = x - _lastX;
        float dy = y - _lastY;
        float dz = z - _lastZ;
        float thresholdSquared = movementThreshold * movementThreshold;
        if (!limitMovement && dx * dx + dy * dy + dz * dz >= thresholdSquared)
            return true;

        double interval = 1.0 / Math.Max(1, updatesPerSecond);
        return now - _lastRenderTime >= interval;
    }

    public void MarkRendered(double now, float x, float y, float z)
    {
        _hasRendered = true;
        _lastRenderTime = now;
        _lastX = x;
        _lastY = y;
        _lastZ = z;
    }

    public void Reset() => _hasRendered = false;
}
