#nullable disable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Final full-resolution presentation, after scene effects and UI.
    /// Caller owns source lifetime and final-camera ordering. No GPU readbacks.</summary>
    public sealed class UpscalingBackbufferSubmission
    {
        private RenderTexture _source;
        private int _frame = -1, _lastSubmitted = -1;
        private bool _linearToSrgb;
        public bool Pending => _source != null;
        public void Arm(RenderTexture source, int frame, bool linearToSrgb)
        {
            if (Pending || frame <= _lastSubmitted) throw new InvalidOperationException("Previous presentation pending or duplicate frame.");
            if (source == null || !source.IsCreated() || source.antiAliasing != 1 || source.useDynamicScale ||
                source.dimension != TextureDimension.Tex2D || source.volumeDepth != 1 || frame < 0)
                throw new ArgumentException("Created single-sample full-resolution source and frame required.");
            _source = source; _frame = frame; _linearToSrgb = linearToSrgb;
        }
        public void Submit(Camera finalCamera, RenderTexture destination, int frame)
        {
            if (!Pending || frame != _frame || frame != Time.frameCount) throw new InvalidOperationException("Presentation source is not from this frame.");
            // Built-in Graphics.Blit(null) follows Camera.main.targetTexture.
            // Never silently redirect final output into another camera's RT.
            var main = destination == null ? Camera.main : null;
            if (main != null && main.targetTexture != null)
                throw new NotSupportedException("Main camera still targets a RenderTexture; backbuffer presentation would be redirected.");
            if (finalCamera == null || finalCamera.targetTexture != null || finalCamera.stereoEnabled ||
                finalCamera.targetDisplay != 0 || finalCamera.rect != new Rect(0, 0, 1, 1) ||
                finalCamera.pixelWidth != Screen.width || finalCamera.pixelHeight != Screen.height ||
                _source.width != finalCamera.pixelWidth || _source.height != finalCamera.pixelHeight)
                throw new NotSupportedException("Presentation camera/output mismatch. Source=" + Describe(_source) + "; screen=" + Screen.width + "x" + Screen.height + "; camera=" + (finalCamera == null ? "null" : finalCamera.pixelWidth + "x" + finalCamera.pixelHeight + ", rect=" + finalCamera.rect + ", display=" + finalCamera.targetDisplay + ", stereo=" + finalCamera.stereoEnabled + ", target=" + Describe(finalCamera.targetTexture)) + "; destination=" + Describe(destination));
            if (destination != null && (!destination.IsCreated() || destination.width != _source.width || destination.height != _source.height ||
                destination.antiAliasing != 1 || destination.useDynamicScale || destination.dimension != TextureDimension.Tex2D || destination.volumeDepth != 1 || destination == _source))
                throw new NotSupportedException("Presentation intermediate destination mismatch: " + Describe(destination));
            var active = RenderTexture.active; bool srgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = _linearToSrgb;
                // A later UI camera may make Unity supply an intermediate here.
                // Honour the image-effect destination; never bypass its final copy.
                Graphics.Blit(_source, destination);
                _lastSubmitted = _frame; _source = null;
            }
            finally { GL.sRGBWrite = srgb; RenderTexture.active = active; }
        }
        private static string Describe(RenderTexture target) => target == null ? "backbuffer" : target.name + " " + target.width + "x" + target.height + " MSAA=" + target.antiAliasing;
        // Only removes a pending presentation reference, not the underlying GPU work.
        public void DiscardPending() { _source = null; }
    }
}
