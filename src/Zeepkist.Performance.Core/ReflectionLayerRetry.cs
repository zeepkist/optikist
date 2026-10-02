namespace ZeepCentraal.Optikist;

public readonly struct ReflectionLayerSearchKey
{
    public ReflectionLayerSearchKey(int manager, int probe, int camera, int staticProbe, int cameraMask, int staticMask, int realtimeMask)
    { Manager = manager; Probe = probe; Camera = camera; StaticProbe = staticProbe; CameraMask = cameraMask; StaticMask = staticMask; RealtimeMask = realtimeMask; }
    private readonly int Manager, Probe, Camera, StaticProbe, CameraMask, StaticMask, RealtimeMask;
    public bool Matches(ReflectionLayerSearchKey other) => Manager == other.Manager && Probe == other.Probe && Camera == other.Camera &&
        StaticProbe == other.StaticProbe && CameraMask == other.CameraMask && StaticMask == other.StaticMask && RealtimeMask == other.RealtimeMask;
}

public sealed class ReflectionLayerRetry
{
    private ReflectionLayerSearchKey _key;
    private double _failedAt;
    private bool _failed;
    public bool ShouldSearch(ReflectionLayerSearchKey key, double now) => !_failed || !_key.Matches(key) || now < _failedAt || now - _failedAt >= 1;
    public void Failed(ReflectionLayerSearchKey key, double now) { _key = key; _failedAt = now; _failed = true; }
    public void Reset() => _failed = false;
}
