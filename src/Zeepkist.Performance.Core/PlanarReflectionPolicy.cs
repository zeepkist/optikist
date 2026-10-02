using System;

namespace ZeepCentraal.Optikist;

public static class PlanarReflectionPolicy
{
    public static bool CaptureDue(int frame, int lastFrame, double now, double lastCapture)
        => frame >= 0 && frame != lastFrame && !double.IsNaN(now) && !double.IsInfinity(now) && now - lastCapture >= 1.0 / 30;
    public static bool RetainSelection(float currentScore, float bestScore)
        => currentScore > 0 && currentScore >= bestScore * 0.8f;
}
