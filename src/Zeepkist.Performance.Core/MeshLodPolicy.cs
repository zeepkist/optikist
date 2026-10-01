using System;

namespace ZeepCentraal.Optikist;

public static class MeshLodPolicy
{
    public const int MaximumEntriesPerFrame = 201;
    public const double FrameBudgetMilliseconds = 2;
    public const int ShadowVerificationFrames = 4;

    public static int NextCursor(int processedIndex, int count)
        => processedIndex + 1 >= count ? 0 : processedIndex + 1;

    public static bool ShouldYield(bool firstPass, int processed, double elapsedMilliseconds)
        => !firstPass && (processed >= MaximumEntriesPerFrame || elapsedMilliseconds >= FrameBudgetMilliseconds);

    // Values match Unity's Off=0, On=1 and TwoSided=2, keeping Core independent of Unity.
    public static int ShadowMode(float distance, float singleSideDistance, float offDistance,
        bool dontDoubleShadow, bool alwaysDoubleShadow)
        => distance < singleSideDistance ? (dontDoubleShadow ? 1 : 2) :
            distance < offDistance ? (alwaysDoubleShadow ? 2 : 1) : 0;

    public static bool ShouldVerifyShadow(int frame, int lastVerified, bool changed)
        => changed || unchecked((uint)(frame - lastVerified)) >= ShadowVerificationFrames;
}
