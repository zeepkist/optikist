using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public readonly struct DxrRacerSubjectSignature : IEquatable<DxrRacerSubjectSignature>
{
    public DxrRacerSubjectSignature(
        int subjectId,
        int representationId,
        int cameraMode,
        int vehicleState,
        int hierarchyRevision,
        bool flyingCamera,
        bool dead,
        bool ragdoll)
    {
        SubjectId = subjectId;
        RepresentationId = representationId;
        CameraMode = cameraMode;
        VehicleState = vehicleState;
        HierarchyRevision = hierarchyRevision;
        FlyingCamera = flyingCamera;
        Dead = dead;
        Ragdoll = ragdoll;
    }

    public int SubjectId { get; }
    public int RepresentationId { get; }
    public int CameraMode { get; }
    public int VehicleState { get; }
    public int HierarchyRevision { get; }
    public bool FlyingCamera { get; }
    public bool Dead { get; }
    public bool Ragdoll { get; }

    public bool Equals(DxrRacerSubjectSignature other)
        => SubjectId == other.SubjectId &&
           RepresentationId == other.RepresentationId &&
           CameraMode == other.CameraMode &&
           VehicleState == other.VehicleState &&
           HierarchyRevision == other.HierarchyRevision &&
           FlyingCamera == other.FlyingCamera &&
           Dead == other.Dead &&
           Ragdoll == other.Ragdoll;

    public override bool Equals(object? obj)
        => obj is DxrRacerSubjectSignature other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = SubjectId;
            hash = (hash * 397) ^ RepresentationId;
            hash = (hash * 397) ^ CameraMode;
            hash = (hash * 397) ^ VehicleState;
            hash = (hash * 397) ^ HierarchyRevision;
            hash = (hash * 397) ^ (FlyingCamera ? 1 : 0);
            hash = (hash * 397) ^ (Dead ? 1 : 0);
            return (hash * 397) ^ (Ragdoll ? 1 : 0);
        }
    }

    public static bool operator ==(DxrRacerSubjectSignature left, DxrRacerSubjectSignature right)
        => left.Equals(right);

    public static bool operator !=(DxrRacerSubjectSignature left, DxrRacerSubjectSignature right)
        => !left.Equals(right);
}

public static class DxrRacerVisibilityPolicy
{
    public static bool IsVisible(
        bool selectedSubject,
        bool rendererEnabled,
        bool forceRenderingOff,
        bool hierarchyActive,
        bool childPathActive)
        => rendererEnabled &&
           !forceRenderingOff &&
           (selectedSubject ? childPathActive : hierarchyActive);
}
