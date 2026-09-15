#nullable disable
using UnityEngine;
using System.Reflection;

namespace ZeepCentraal.Optikist
{
    /// <summary>No hooks or rendering changes. Invoke before deciding whether to acquire a camera.</summary>
    public static class UpscalingGameCameraSelection
    {
        private static readonly FieldInfo LevelField = typeof(GameMaster).GetField("GlobalLevel", BindingFlags.Instance | BindingFlags.NonPublic);
        public static string UnsupportedReason(Camera callback, out UpscalingCameraRole role, RenderTexture preparedTarget = null)
        {
            var manager = PlayerManager.Instance;
            var master = manager == null ? null : manager.currentMaster;
            role = UpscalingCameraRole.Unsupported;
            if (master != null && (LevelField == null || LevelField.FieldType != typeof(LevelScriptableObject)))
                return "Gameplay level field layout is unsupported.";
            var level = master == null ? null : LevelField.GetValue(master) as LevelScriptableObject;
            if (master != null && level == null) return "Gameplay level state is unavailable.";
            // EnableFlyingCamera2 updates this reference on entering photomode.
            // A prior gameplay camera callback must never acquire the new camera's frame.
            return UpscalingCameraSelection.UnsupportedReason(callback,
                manager == null ? null : manager.cameraPlayer1,
                master != null,
                manager != null && manager.amountOfPlayers != 1 ? manager.amountOfPlayers :
                    master == null || master.carSetups == null ? 0 : master.carSetups.Count,
                master != null && master.isPhotoMode,
                level != null && level.IsTestLevel, out role, preparedTarget);
        }
    }
}
