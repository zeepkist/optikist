using UnityEngine;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

[DefaultExecutionOrder(-10000)]
internal sealed class DxrCameraHook : MonoBehaviour
{
    public void Initialize(Camera owner) => Owner = owner;

    public Camera? Owner { get; private set; }

    private void OnPreRender()
    {
        if (Owner != null)
            DxrRuntimeV2.PrepareFrame(Owner);
    }

    private void OnPostRender()
    {
        if (Owner != null)
            DxrRuntimeV2.PostRender(Owner);
    }

    private void OnDestroy() => Owner = null;
}
