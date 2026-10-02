using System;

namespace ZeepCentraal.Optikist;

public static class HybridReflectionPolicy
{
    public static bool SupportsScreenSpace(bool deferred, bool motionVectors, bool compute,
        bool copyTexture, bool shader, bool downsample, bool stereo)
        => deferred && motionVectors && compute && copyTexture && shader && downsample && !stereo;

    public static bool ValidVolume(float x, float y, float z)
        => Finite(x) && Finite(y) && Finite(z) && x > 0 && y > 0 && z > 0;

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
