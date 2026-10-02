using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

public enum ReflectionCaptureSubjectKind
{
    None,
    LocalPlayer,
    SpectatedGhost,
}

public enum ReflectionTimeSlicingPolicy
{
    Original,
    IndividualFaces,
    AllFacesAtOnce,
}

public static class ReflectionCapturePolicy
{
    public const int FirstProxyLayer = 25;
    public const int LastProxyLayer = 31;

    public static bool NeedsCaptureGeometry(bool pending, int startedFrame, int currentFrame, bool individualFaces)
        => pending && (individualFaces || unchecked((uint)(currentFrame - startedFrame)) <= 1);

    internal static bool ShouldSynchronizeProxies(bool throttling, bool captureDue, bool captureInFlight)
        => !throttling || captureDue || captureInFlight;

    public static bool ShouldFollowCamera(
        bool pluginEnabled,
        bool optionEnabled,
        bool realtimeReflectionsEnabled,
        bool splitScreen,
        bool probeActive,
        bool activeCameraAvailable)
        => pluginEnabled &&
           optionEnabled &&
           realtimeReflectionsEnabled &&
           !splitScreen &&
           probeActive &&
           activeCameraAvailable;

    public static ReflectionCaptureSubjectKind SelectSubject(
        bool photoMode,
        bool spectatedGhostAvailable,
        bool localPlayerAvailable)
    {
        if (photoMode && spectatedGhostAvailable)
            return ReflectionCaptureSubjectKind.SpectatedGhost;
        return localPlayerAvailable
            ? ReflectionCaptureSubjectKind.LocalPlayer
            : ReflectionCaptureSubjectKind.None;
    }

    public static ReflectionTimeSlicingPolicy SelectTimeSlicing(
        bool cameraFollowing,
        bool scriptedProbeTimeSlicing)
    {
        if (cameraFollowing)
            return ReflectionTimeSlicingPolicy.AllFacesAtOnce;
        return scriptedProbeTimeSlicing
            ? ReflectionTimeSlicingPolicy.IndividualFaces
            : ReflectionTimeSlicingPolicy.Original;
    }

    public static int SelectSafeProxyLayer(
        int activeCameraMask,
        int staticProbeMask,
        int realtimeProbeMask,
        IReadOnlyList<bool> occupiedLayers)
    {
        for (int layer = FirstProxyLayer; layer <= LastProxyLayer; layer++)
        {
            int bit = 1 << layer;
            if ((activeCameraMask & bit) == 0 &&
                (staticProbeMask & bit) == 0 &&
                (realtimeProbeMask & bit) == 0 &&
                (layer >= occupiedLayers.Count || !occupiedLayers[layer]))
            {
                return layer;
            }
        }
        return -1;
    }

    public static int AddLayerToMask(int mask, int layer)
        => IsProxyLayer(layer) ? mask | (1 << layer) : mask;

    public static int RemoveLayerFromMask(int mask, int layer)
        => IsProxyLayer(layer) ? mask & ~(1 << layer) : mask;

    public static bool IsProxyLayer(int layer)
        => layer >= FirstProxyLayer && layer <= LastProxyLayer;
}
