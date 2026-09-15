#nullable disable
using System;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Read-only UI routing gate. Call with a fresh root-canvas snapshot
    /// before camera takeover; do not infer screen UI compatibility from scene pixels.</summary>
    public static class UpscalingUiCompatibility
    {
        public static string UnsupportedReason(Camera scene, Canvas[] canvases, Camera explicitlyRenderedUi = null)
        {
            if (scene == null || canvases == null) return "Scene camera/UI snapshot unavailable.";
            foreach (var canvas in canvases)
            {
                if (canvas == null) return "UI snapshot contains a destroyed canvas; refresh routing.";
                if (!canvas.isActiveAndEnabled || !canvas.isRootCanvas) continue;
                if (canvas.renderMode == RenderMode.WorldSpace) continue; // Scene text stays in the Hx/FSR scene.
                if (canvas.targetDisplay != 0) return "Secondary-display screen UI is not supported.";
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay) continue;
                var ui = canvas.worldCamera;
                if (ui == null) return "Screen-space UI has no explicit camera.";
                if (ui == scene) return "Screen-space canvas uses the scene camera; full-resolution UI routing is required: " + canvas.name;
                if ((!ui.isActiveAndEnabled && (ui != explicitlyRenderedUi || !ui.gameObject.activeInHierarchy)) || ui.targetTexture != null || ui.stereoEnabled || ui.targetDisplay != 0 ||
                    ui.rect != new Rect(0, 0, 1, 1) || ui.depth <= scene.depth ||
                    (ui.clearFlags != CameraClearFlags.Depth && ui.clearFlags != CameraClearFlags.Nothing))
                    return "Screen-space UI camera does not preserve full-resolution scene presentation: " + canvas.name;
            }
            return string.Empty;
        }
    }
}
