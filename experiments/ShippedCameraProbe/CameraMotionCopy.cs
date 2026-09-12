using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // Capture the owning camera's built-in buffer, never a process-global texture binding.
    internal sealed class CameraMotionCopy : IDisposable
    {
        private Camera _camera;
        private CommandBuffer _commands;
        private RenderTexture _copy;
        public CameraMotionCopy(Camera camera)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                throw new NotSupportedException("Float motion capture target unavailable.");
            _camera = camera;
            var active = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            try
            {
                _copy = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                RenderTexture.active = _copy; GL.sRGBWrite = false;
                // Detect a callback that reads before the copy event actually ran.
                GL.Clear(false, true, new Color(12345, -12345, 0, 1));
                _commands = new CommandBuffer { name = "Gate A camera-local motion copy" };
                _commands.Blit(BuiltinRenderTextureType.MotionVectors, _copy);
                camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, _commands);
            }
            catch { Dispose(); throw; }
            finally { RenderTexture.active = active; GL.sRGBWrite = srgb; }
        }
        public string Measure(RotationMotionReference reference = null)
        {
            if (_copy == null) throw new ObjectDisposedException(nameof(CameraMotionCopy));
            string comparison = "rotationReference=unavailable-translation-or-history";
            string result = MotionTextureProbe.Measure(_copy, values => { if (reference != null) comparison = reference.Compare(values); });
            if (result.Contains("meanX=12345, meanY=-12345, peak=12345"))
                throw new InvalidOperationException("Camera-local motion copy event did not execute before readback.");
            return "capture=BeforeImageEffects/BuiltinMotionVectors, " + result + ", " + comparison;
        }
        public void Dispose()
        {
            if (_camera != null && _commands != null) _camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, _commands);
            _camera = null;
            if (_commands != null) { _commands.Release(); _commands = null; }
            if (_copy != null) { RenderTexture.ReleaseTemporary(_copy); _copy = null; }
        }
    }
}
