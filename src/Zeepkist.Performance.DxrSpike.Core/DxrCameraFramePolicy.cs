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

    public static uint InstanceMask(bool active) => active ? 0xffu : 0u;
}
