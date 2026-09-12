#nullable disable
using System;
using System.Reflection;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Read-only fail-closed guard. Caller separately validates the supplied post-process layer contract.</summary>
    public static class UpscalingImageEffectCompatibility
    {
        public static string UnsupportedReason(Camera camera, Behaviour validatedLayer)
            => UnsupportedReason(camera, validatedLayer, null);
        public static string UnsupportedReason(Camera camera, Behaviour validatedLayer, UpscalingHxComposite hx)
        {
            if (camera == null) return "Camera is missing.";
            if (validatedLayer != null && (validatedLayer.gameObject != camera.gameObject || !validatedLayer.isActiveAndEnabled))
                return "Validated post-process layer is not active on this camera.";
            Behaviour normal = null;
            if (hx != null)
            {
                if (hx.CameraId != camera.GetInstanceID()) return "Hx compositor belongs to another camera.";
                normal = hx.NormalCallback;
            }
            foreach (var component in camera.GetComponents<MonoBehaviour>())
            {
                if (component == null) return "Camera has a missing script; image-effect ordering is unknown.";
                if (!component.isActiveAndEnabled || component == validatedLayer || component == normal) continue;
                // Walk declared methods: private base image effects must not disappear
                // merely because reflection was performed on the most-derived type.
                for (Type type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                {
                    var method = type.GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public |
                        BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null,
                        new[] { typeof(RenderTexture), typeof(RenderTexture) }, null);
                    if (method != null)
                        return "Uncoordinated image effect requires ordering validation: " + component.GetType().FullName;
                }
            }
            return string.Empty;
        }
    }
}
