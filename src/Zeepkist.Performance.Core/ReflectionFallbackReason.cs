namespace ZeepCentraal.Optikist;

// Stable CSV codes. Rendering counters measure submissions, not completed GPU work.
public enum ReflectionFallbackReason
{
    None = 0, Disabled = 1, WaitingCamera = 2, UnsupportedCamera = 3, MissingCapability = 4,
    PatchUnavailable = 5, Suppressed = 6, NoSurfaces = 7, MissingBundle = 8, WaitingCapture = 9, RuntimeFailure = 10,
}
