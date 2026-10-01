namespace ZeepCentraal.Optikist;

// Shared workload thresholds and result identity; engine ownership stays in Mod.
public static class JobBatchPolicy
{
    public const int RemoteWheelThreshold = 32;
    public const int NumericalThreshold = 128;
    public static bool UseJobs(int count, int threshold) => count >= threshold;
    public static bool CanApply(int capturedGeneration, int generation, int capturedFrame, int frame, bool ownerActive)
        => ownerActive && capturedGeneration == generation && capturedFrame == frame;
}
