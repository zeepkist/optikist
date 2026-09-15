#nullable disable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    // One-shot observation of an unowned camera. Never changes its target,
    // projection, AA, depth flags, material or post-processing state.
    public sealed class UpscalingOpaqueBaseline
    {
        private Camera _camera;
        private CommandBuffer _commands;
        private RenderTexture _copy;
        private volatile bool _done, _error;
        private bool _detached;
        private static readonly System.Collections.Generic.List<UpscalingOpaqueBaseline> Retained = new System.Collections.Generic.List<UpscalingOpaqueBaseline>();
        private bool _abandoned;
        public bool Finished { get; private set; }
        public bool Stopped => Finished || _abandoned;
        public UpscalingOpaqueBaseline(Camera camera, Action<CommandBuffer, RenderTexture> recordReadbacks)
        {
            if (camera == null || camera.targetTexture != null || !camera.isActiveAndEnabled || recordReadbacks == null)
                throw new ArgumentException("Active unowned display camera required.");
            _camera = camera;
            _copy = new RenderTexture(camera.pixelWidth, camera.pixelHeight, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                { name = "Optikist one-shot vanilla opaque baseline" };
            if (!_copy.Create()) { UnityEngine.Object.Destroy(_copy); throw new InvalidOperationException("Baseline allocation failed."); }
            _commands = new CommandBuffer { name = "Optikist one-shot vanilla opaque evidence" };
            try
            {
                _commands.Blit(BuiltinRenderTextureType.CameraTarget, _copy);
                recordReadbacks(_commands, _copy);
                // Completion follows every consumer, including their staging copies.
                _commands.RequestAsyncReadback(_copy, 0, 0, 1, 0, 1, 0, 1, r => { _error = r.hasError; _done = true; });
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _commands);
                Camera.onPostRender += AfterRender;
            }
            catch { _commands.Dispose(); _copy.Release(); UnityEngine.Object.Destroy(_copy); throw; }
        }
        private void AfterRender(Camera camera)
        {
            if (camera != _camera) return;
            Detach(); // Never replay requests on another frame.
        }
        public void Detach()
        {
            if (_detached) return;
            Camera.onPostRender -= AfterRender;
            if (_camera != null) _camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _commands);
            _detached = true;
        }
        public bool Poll()
        {
            if (Finished) return true;
            if (!_detached || !_done) return false;
            if (_error) throw new InvalidOperationException("Baseline GPU readback failed; resources retained until exit.");
            _commands.Dispose(); _commands = null;
            _copy.Release(); UnityEngine.Object.Destroy(_copy); _copy = null; _camera = null;
            Finished = true; return true;
        }
        public void Abandon()
        {
            Detach();
            if (Stopped) return;
            _abandoned = true;
            Retained.Add(this); // Unknown submission state: retain until exit.
        }
    }
}
