using System;

namespace ZeepCentraal.ZeepkistPerformance;

public static class FrameSchedulers
{
    public static bool ShouldRunPhase(int frame, int phase, int interval, bool immediate)
    {
        if (immediate)
            return true;

        interval = Math.Max(1, interval);
        int normalizedFrame = PositiveModulo(frame, interval);
        int normalizedPhase = PositiveModulo(phase, interval);
        return normalizedFrame == normalizedPhase;
    }

    private static int PositiveModulo(int value, int divisor)
    {
        int result = value % divisor;
        return result < 0 ? result + divisor : result;
    }
}
