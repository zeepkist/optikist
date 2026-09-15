#nullable disable
using System;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Runs after the scene and the leased full-resolution UI composition camera.
    // Bind display attachments before camera enumeration; honour Unity's final copy.
    public sealed class Fsr31GameplayPresenter : MonoBehaviour
    {
        private Camera _camera;
        private readonly UpscalingBackbufferSubmission _submission = new UpscalingBackbufferSubmission();
        private Action<int> _complete;
        private Action<Exception> _failure;
        private Action _beforePresentation;
        public event Action<RenderTexture> Submitted;
        public Action<RenderTexture> IdlePresentation;
        public Action BeforeSubmit;
        public static Fsr31GameplayPresenter Create(Camera scene, Action<int> complete, Action<Exception> failure, Action beforePresentation = null)
        {
            var owner = new GameObject("Optikist FSR presentation") { hideFlags = HideFlags.HideAndDontSave };
            var presenter = owner.AddComponent<Fsr31GameplayPresenter>();
            presenter._camera = owner.AddComponent<Camera>();
            presenter._camera.enabled = false; presenter._camera.cullingMask = 0;
            presenter._camera.renderingPath = RenderingPath.Forward;
            // Scene colour is replaced by our blit; never inherit the preceding
            // low-resolution camera's depth attachment for full-size presentation.
            presenter._camera.clearFlags = CameraClearFlags.Depth;
            presenter._camera.allowHDR = false; presenter._camera.allowMSAA = false;
            presenter._camera.allowDynamicResolution = false;
            presenter._complete = complete; presenter._failure = failure;
            presenter._beforePresentation = beforePresentation;
            try { presenter.PrepareOrder(scene); return presenter; }
            catch { presenter.Close(); throw; }
        }
        public void PrepareOrder(Camera scene)
        {
            float later = float.PositiveInfinity;
            foreach (var other in Camera.allCameras)
            {
                if (other == scene || other == _camera || other.targetTexture != null || other.cameraType != CameraType.Game) continue;
                if (other.depth == scene.depth) throw new NotSupportedException("Another backbuffer camera shares scene depth; presentation order is ambiguous.");
                if (other.depth > scene.depth) later = Mathf.Min(later, other.depth);
            }
            float depth = float.IsPositiveInfinity(later) ? scene.depth + 1 : scene.depth + (later - scene.depth) * .5f;
            if (!(depth > scene.depth) || !(depth < later)) throw new NotSupportedException("No distinct camera depth is available for FSR presentation.");
            _camera.depth = depth;
            // Binding in OnPreCull is too late: Unity may already have chosen an
            // image-effect chain sized from the preceding offscreen scene target.
            _camera.SetTargetBuffers(Display.main.colorBuffer, Display.main.depthBuffer);
            _camera.enabled = true; // Prepared in Tick, before Unity enumerates frame cameras.
        }
        public void Arm(RenderTexture output, int frame)
            => _submission.Arm(output, frame, QualitySettings.activeColorSpace == ColorSpace.Linear);
        private void OnPreCull()
        {
            if (!_submission.Pending) return;
            try
            {
                _beforePresentation?.Invoke();
            }
            catch (Exception error) { _failure(error); }
        }
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            try
            {
                if (!_submission.Pending) { Graphics.Blit(source, destination); IdlePresentation?.Invoke(destination); return; }
                BeforeSubmit?.Invoke();
                // Copy scene + full-resolution UI into Unity's actual destination.
                _submission.Submit(_camera, destination, Time.frameCount);
                Submitted?.Invoke(destination);
                _complete(Time.frameCount);
            }
            catch (Exception error) { _failure(error); }
            finally { RenderTexture.active = destination; }
        }
        public void Close()
        {
            if (_camera != null) _camera.enabled = false;
            _submission.DiscardPending();
            if (gameObject != null) Destroy(gameObject);
        }
    }

    // A disabled, plugin-owned camera renders explicitly after scene submission.
    // Target-texture cameras otherwise enter Unity's offscreen queue before screen
    // cameras regardless of the intended scene/UI handoff.
    public static class Fsr31GameplayUiComposition
    {
        public static void Render(Camera ui, RenderTexture target)
        {
            if (ui == null || ui.enabled || Camera.current == ui || ui.targetTexture != null)
                throw new InvalidOperationException("UI composition requires an idle disabled owned camera.");
            if (target != null && (!target.IsCreated() || target.width != Screen.width || target.height != Screen.height || target.antiAliasing != 1))
                throw new NotSupportedException("UI composition target must be full-resolution and single-sample.");
            var active = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            try
            {
                ui.targetTexture = target;
                ui.enabled = true;
                Canvas.ForceUpdateCanvases();
                ui.Render();
            }
            finally { ui.enabled = false; ui.targetTexture = null; RenderTexture.active = active; GL.sRGBWrite = srgb; }
        }
    }
}
