#nullable disable
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Read-only eligibility before coordinator ownership; never call during an owned frame.</summary>
    public static class UpscalingCameraSelection
    {
        public static string UnsupportedReason(Camera callback, Camera authoritativeCamera,
            bool hasMaster, int localCarCount, bool photoMode, bool editorPlaytest,
            out UpscalingCameraRole role, RenderTexture preparedTarget = null)
        {
            role = UpscalingCameraRole.Unsupported;
            if (!hasMaster) return "No active gameplay master.";
            if (localCarCount != 1) return "Exactly one local car is required; split-screen and incomplete setup are unsupported.";
            if (authoritativeCamera == null) return "Active player camera is missing.";
            if (callback == null || callback != authoritativeCamera) return "Callback is not the active player camera.";
            if (!callback.isActiveAndEnabled) return "Active player camera is disabled.";
            var candidate = photoMode ? UpscalingCameraRole.Photomode :
                editorPlaytest ? UpscalingCameraRole.EditorPlaytest : UpscalingCameraRole.Gameplay;
            string reason = UpscalingCameraCoordinator.UnsupportedReason(callback, candidate, preparedTarget);
            if (reason.Length != 0) return reason;
            role = candidate;
            return string.Empty;
        }
    }
}
