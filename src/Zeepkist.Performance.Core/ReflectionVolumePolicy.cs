namespace ZeepCentraal.Optikist;

public static class ReflectionVolumePolicy
{
    public static bool ValidVolume(float x, float y, float z)
        => Finite(x) && Finite(y) && Finite(z) && x > 0 && y > 0 && z > 0;

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
