namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public static class DxrCameraFramePolicy
{
    public static bool RendersIntoTexture(bool hasTargetTexture, bool forceIntoRenderTexture)
        => hasTargetTexture || forceIntoRenderTexture;

    public static bool IsCurrentCamera(
        int attachedCameraId,
        int callbackCameraId,
        int activeCameraId,
        int activeCameraCount)
        => activeCameraCount == 1 &&
           attachedCameraId == callbackCameraId &&
           callbackCameraId == activeCameraId;

    public static int SelectAuthority(
        int flyingCameraId,
        bool flyingCameraActive,
        int playerOneCameraId)
        => flyingCameraActive && flyingCameraId != 0
            ? flyingCameraId
            : playerOneCameraId;

    public static int SelectCallbackAuthority(
        int resolvedAuthorityId,
        int callbackCameraId,
        bool callbackIsActiveFlyingCamera)
        => callbackIsActiveFlyingCamera && callbackCameraId != 0
            ? callbackCameraId
            : resolvedAuthorityId;

    public static bool IsGameplayOutputCamera(
        bool enabled,
        bool activeInHierarchy,
        bool gameCamera,
        bool primaryDisplay,
        bool hasTargetTexture,
        bool deferred,
        int callbackCameraId,
        int authorityCameraId,
        int activePlayerCameraCount)
        => enabled &&
           activeInHierarchy &&
           gameCamera &&
           primaryDisplay &&
           !hasTargetTexture &&
           deferred &&
           activePlayerCameraCount == 1 &&
           callbackCameraId != 0 &&
           callbackCameraId == authorityCameraId;

    public static bool IsCurrentFrame(
        int capturedFrame,
        int currentFrame,
        int capturedWidth,
        int capturedHeight,
        int currentWidth,
        int currentHeight)
        => capturedFrame == currentFrame &&
           capturedWidth == currentWidth &&
           capturedHeight == currentHeight &&
           currentWidth > 0 &&
           currentHeight > 0;

    public static bool CanRenderGeometry(bool cameraGeometryPending, bool ready, bool hasGeometry)
        => !cameraGeometryPending && ready && hasGeometry;

    public static bool IsViewDiscontinuity(DxrPoint previous, DxrPoint current, float threshold)
        => threshold > 0f && previous.DistanceSquared(current) >= threshold * threshold;

    public static uint InstanceMask(bool active) => active ? 0xffu : 0u;
}
