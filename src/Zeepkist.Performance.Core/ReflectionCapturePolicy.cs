namespace ZeepCentraal.ZeepkistPerformance;

public static class ReflectionCapturePolicy
{
    public static bool ShouldUseCameraOrigin(
        bool pluginEnabled,
        bool optionEnabled,
        bool realtimeReflectionsEnabled,
        bool splitScreen,
        bool probeActive,
        bool activeCameraAvailable,
        bool localPlayerAvailable,
        bool targetReflectionCamera)
        => pluginEnabled &&
           optionEnabled &&
           realtimeReflectionsEnabled &&
           !splitScreen &&
           probeActive &&
           activeCameraAvailable &&
           localPlayerAvailable &&
           targetReflectionCamera;
}
