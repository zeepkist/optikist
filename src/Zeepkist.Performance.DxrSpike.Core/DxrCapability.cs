namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public enum DxrCapabilityFailure
{
    None,
    Disabled,
    UnsupportedScene,
    UnsupportedPlatform,
    NotDirect3D12,
    RayTracingUnavailable,
    NoCamera,
    SplitScreen,
    NotDeferred,
}

public readonly struct DxrCapabilityInput
{
    public DxrCapabilityInput(
        bool enabled,
        bool supportedScene,
        bool windows64,
        bool direct3D12,
        bool supportsRayTracing,
        int activeCameraCount,
        bool deferred)
    {
        Enabled = enabled;
        SupportedScene = supportedScene;
        Windows64 = windows64;
        Direct3D12 = direct3D12;
        SupportsRayTracing = supportsRayTracing;
        ActiveCameraCount = activeCameraCount;
        Deferred = deferred;
    }

    public bool Enabled { get; }
    public bool SupportedScene { get; }
    public bool Windows64 { get; }
    public bool Direct3D12 { get; }
    public bool SupportsRayTracing { get; }
    public int ActiveCameraCount { get; }
    public bool Deferred { get; }
}

public static class DxrCapability
{
    public static DxrCapabilityFailure Evaluate(in DxrCapabilityInput input)
    {
        if (!input.Enabled)
            return DxrCapabilityFailure.Disabled;
        if (!input.SupportedScene)
            return DxrCapabilityFailure.UnsupportedScene;
        if (!input.Windows64)
            return DxrCapabilityFailure.UnsupportedPlatform;
        if (!input.Direct3D12)
            return DxrCapabilityFailure.NotDirect3D12;
        if (!input.SupportsRayTracing)
            return DxrCapabilityFailure.RayTracingUnavailable;
        if (input.ActiveCameraCount == 0)
            return DxrCapabilityFailure.NoCamera;
        if (input.ActiveCameraCount != 1)
            return DxrCapabilityFailure.SplitScreen;
        if (!input.Deferred)
            return DxrCapabilityFailure.NotDeferred;
        return DxrCapabilityFailure.None;
    }
}
