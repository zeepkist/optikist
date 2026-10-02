using UnityEngine;

namespace ZeepCentraal.Optikist
{
    public static class PlanarReflectionMath
    {
        public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public static bool WorldPlane(Matrix4x4 matrix, Vector3 point, Vector3 normal, out Vector4 plane)
        {
            point = matrix.MultiplyPoint(point); normal = matrix.inverse.transpose.MultiplyVector(normal);
            plane = default;
            if (!Finite(point.x) || !Finite(point.y) || !Finite(point.z) || !Finite(normal.x) || !Finite(normal.y) || !Finite(normal.z) || normal.sqrMagnitude < 0.000001f) return false;
            normal.Normalize(); plane = new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, point));
            return Finite(plane.w);
        }
        public static float ProjectedArea(Matrix4x4 viewProjection, Bounds bounds)
        {
            var minimum = new Vector2(1, 1); var maximum = Vector2.zero;
            for (int i = 0; i < 8; i++)
            {
                var point = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector4 clip = viewProjection * new Vector4(point.x, point.y, point.z, 1);
                if (clip.w <= 0.0001f) return 1; // Near-plane intersection stays a conservative candidate.
                var uv = new Vector2(Mathf.Clamp01(clip.x / clip.w * 0.5f + 0.5f), Mathf.Clamp01(clip.y / clip.w * 0.5f + 0.5f));
                minimum = Vector2.Min(minimum, uv); maximum = Vector2.Max(maximum, uv);
            }
            return (maximum.x - minimum.x) * (maximum.y - minimum.y);
        }
        // Plane normal must be normalized. Translation uses signed plane distance.
        public static Matrix4x4 ReflectionMatrix(Vector4 plane)
        {
            Matrix4x4 result = Matrix4x4.identity;
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 4; column++)
                    result[row, column] -= 2 * plane[row] * plane[column];
            return result;
        }
    }
}
