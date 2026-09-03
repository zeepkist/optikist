using UnityEngine;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrCameraHook : MonoBehaviour
{
    public void Initialize(Camera owner) => Owner = owner;

    public Camera? Owner { get; private set; }

    private void OnPreRender()
    {
        if (Owner != null)
            DxrRuntime.PrepareFrame(Owner);
    }

    private void OnDestroy() => Owner = null;
}
