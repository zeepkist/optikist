using System;
using UnityEngine;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // Only static scene points under rotation around a stationary camera centre.
    // Diagnostic convention comparison, never automatic backend convention selection.
    internal sealed class RotationMotionReference
    {
        private readonly Matrix4x4 _reproject;
        private readonly int _width, _height;
        public RotationMotionReference(Matrix4x4 previousVp, Matrix4x4 currentVp, int width, int height)
        {
            if (width <= 0 || height <= 0 || Math.Abs(currentVp.determinant) < 1e-12f)
                throw new ArgumentException("Invalid rotation-reference dimensions/matrix.");
            _reproject = previousVp.Equals(currentVp) ? Matrix4x4.identity : previousVp * currentVp.inverse;
            for (int i = 0; i < 16; i++)
                if (float.IsNaN(_reproject[i]) || float.IsInfinity(_reproject[i]))
                    throw new ArgumentException("Nonfinite rotation-reference matrix.");
            _width = width; _height = height;
        }
        public static RotationMotionReference CameraRelative(Matrix4x4 previousProjection, Matrix4x4 previousView,
            Matrix4x4 currentProjection, Matrix4x4 currentView, int width, int height)
        {
            // Translation must cancel analytically for pure rotation. Do not invert a
            // world-space VP or reconstruct the camera centre from an inverse float view.
            previousView.SetColumn(3, new Vector4(0, 0, 0, 1));
            currentView.SetColumn(3, new Vector4(0, 0, 0, 1));
            return new RotationMotionReference(previousProjection * previousView,
                currentProjection * currentView, width, height);
        }
        public string Compare(Color[] values)
        {
            if (values == null || values.Length != 4096) throw new ArgumentException("Expected 64x64 motion grid.");
            var errors = new float[4096];
            int count = 0;
            double sum = 0, opposite = 0;
            for (int i = 0; i < values.Length; i++)
            {
                float u = (i % 64 + .5f) / 64, v = (i / 64 + .5f) / 64;
                Vector4 previous = _reproject * new Vector4(u * 2 - 1, v * 2 - 1, .5f, 1);
                if (previous.w <= .000001f) continue;
                float pu = (previous.x / previous.w + 1) * .5f, pv = (previous.y / previous.w + 1) * .5f;
                if (pu < 0 || pu > 1 || pv < 0 || pv > 1) continue;
                float x = values[i].r, y = values[i].g;
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) continue;
                float ex = u - pu, ey = v - pv;
                float error = Mathf.Max(Mathf.Abs(x - ex) * _width, Mathf.Abs(y - ey) * _height);
                errors[count++] = error; sum += error;
                opposite += Mathf.Max(Mathf.Abs(x + ex) * _width, Mathf.Abs(y + ey) * _height);
            }
            if (count == 0) return "rotationReference=unavailable-no-valid-cells";
            Array.Sort(errors, 0, count);
            return FormattableString.Invariant($"rotationReference=currentUV-minus-previousUV/camera-viewport-projection, compared={count}, meanErrorPx={sum / count:G9}, p90ErrorPx={errors[(int)Math.Ceiling(count * .9) - 1]:G9}, oppositeSignMeanErrorPx={opposite / count:G9}");
        }
    }
}
