using UnityEngine;

namespace ZeepCentraal.Optikist;

// Opt-in surface. Add to a flat MeshRenderer; LocalNormal describes its visible reflecting side.
public sealed class PlanarReflectionSurface : MonoBehaviour
{
    public Vector3 LocalNormal = Vector3.up;
    public Vector3 LocalPlanePoint = Vector3.zero;
    [Range(0, 1)] public float Strength = 0.9f;
    public int MaterialIndex;
    public float MaxDistance = 80f;
    internal MeshRenderer? Surface;
    internal MeshFilter? Mesh;
    private void OnEnable()
    {
        Surface = GetComponent<MeshRenderer>(); Mesh = GetComponent<MeshFilter>();
        if (Surface != null && Mesh != null && Mesh.sharedMesh != null) PlanarReflectionRuntime.Register(this);
    }
    private void OnDisable() => PlanarReflectionRuntime.Unregister(this);
}

