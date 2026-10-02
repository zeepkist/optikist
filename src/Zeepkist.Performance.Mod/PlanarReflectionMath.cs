using UnityEngine;

namespace ZeepCentraal.Optikist
{
    public static class PlanarReflectionMath
    {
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
