using UnityEngine;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal readonly struct DxrRacerSubject
{
    public DxrRacerSubject(
        SetupCar? localCar,
        NetworkedZeepkistGhost? ghost,
        Transform? primaryRoot,
        Transform? secondaryRoot,
        DxrRacerSubjectSignature signature,
        bool ragdoll)
    {
        LocalCar = localCar;
        Ghost = ghost;
        PrimaryRoot = primaryRoot;
        SecondaryRoot = secondaryRoot;
        Signature = signature;
        IsRagdoll = ragdoll;
    }

    public SetupCar? LocalCar { get; }
    public NetworkedZeepkistGhost? Ghost { get; }
    public Transform? PrimaryRoot { get; }
    public Transform? SecondaryRoot { get; }
    public DxrRacerSubjectSignature Signature { get; }
    public bool IsRagdoll { get; }

    public string Describe()
    {
        if (Ghost != null)
            return $"online:{Ghost.GetInstanceID()}:{(IsRagdoll ? "cameraman" : "soapbox")}";
        if (LocalCar != null)
            return $"local:{LocalCar.GetInstanceID()}:{(IsRagdoll ? "ragdoll" : "driving")}";
        return "none";
    }
}

internal static class DxrRacerSubjectResolver
{
    public static bool TryGetFlyingCamera(GameMaster? master, out FlyingCameraScript? flying, out Camera? camera)
    {
        flying = null;
        camera = null;
        if (master == null || master.flyingCamera == null)
            return false;

        Transform transform = master.flyingCamera.GetCameraTransform();
        if (transform == null)
            return false;
        flying = transform.GetComponent<FlyingCameraScript>();
        camera = flying == null ? transform.GetComponent<Camera>() : flying.GetTheCamera();
        return flying != null && camera != null &&
            flying.gameObject.activeInHierarchy && camera.enabled && camera.gameObject.activeInHierarchy;
    }

    public static DxrRacerSubject Resolve()
    {
        PlayerManager manager = PlayerManager.Instance;
        GameMaster? master = manager == null ? null : manager.currentMaster;
        bool flyingActive = TryGetFlyingCamera(master, out FlyingCameraScript? flying, out _);
        NetworkedZeepkistGhost? ghost = null;
        if (flyingActive && flying != null && flying.currentTarget != null)
            ghost = flying.currentTarget.ghost;

        if (ghost != null)
        {
            Transform? representation = GetGhostRepresentation(ghost);
            bool ragdoll = representation != null && ghost.cameraManModel != null &&
                ReferenceEquals(representation, ghost.cameraManModel.transform);
            int ghostHierarchy = representation == null ? 0 : representation.childCount;
            var signature = new DxrRacerSubjectSignature(
                ghost.GetInstanceID(),
                representation == null ? 0 : representation.GetInstanceID(),
                flying == null ? -1 : flying.currentCameraState,
                ghost.zeepkistPowerUp,
                ghostHierarchy,
                true,
                ghost.isDead,
                ragdoll);
            return new DxrRacerSubject(null, ghost, representation, null, signature, ragdoll);
        }

        SetupCar? car = null;
        if (master != null && master.carSetups != null && master.carSetups.Count != 0)
            car = master.carSetups[0];
        if (car == null)
            return default;

        bool dead = car.characterDamage != null && car.characterDamage.IsDead();
        Transform? ragdollRoot = car.deadRagdoll != null && (car.deadRagdoll.activeSelf || dead)
            ? car.deadRagdoll.transform
            : null;
        int localHierarchy = (car.transform.childCount * 397) ^ (ragdollRoot == null ? 0 : ragdollRoot.childCount);
        var localSignature = new DxrRacerSubjectSignature(
            car.GetInstanceID(),
            ragdollRoot == null ? car.GetInstanceID() : ragdollRoot.GetInstanceID(),
            flying == null ? -1 : flying.currentCameraState,
            car.cc == null ? -1 : car.cc.currentZeepkistState,
            localHierarchy,
            flyingActive,
            dead,
            ragdollRoot != null);
        return new DxrRacerSubject(car, null, car.transform, ragdollRoot, localSignature, ragdollRoot != null);
    }

    public static Transform? GetGhostRepresentation(NetworkedZeepkistGhost ghost)
    {
        SetupModelCar? cameraManModel = ghost.cameraManModel;
        bool cameraMan = cameraManModel != null &&
            (cameraManModel.gameObject.activeSelf || ghost.isDead || ghost.isPhotoMode || ghost.drawState == 0);
        if (cameraMan)
            return cameraManModel!.transform;
        return ghost.ghostModel == null ? null : ghost.ghostModel.transform;
    }
}
