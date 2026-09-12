#nullable disable
using System;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Runs as a separate empty camera after the scene camera, before later UI
    // cameras. The scene camera's implicit final blit cannot overwrite FSR output.
    public sealed class Fsr31GameplayPresenter : MonoBehaviour
    {
        private Camera _camera;
        private readonly UpscalingBackbufferSubmission _submission = new UpscalingBackbufferSubmission();
        private Action<int> _complete;
        private Action<Exception> _failure;
        private Action _beforePresentation;
        public event Action<RenderTexture> Submitted;
        public static Fsr31GameplayPresenter Create(Camera scene, Action<int> complete, Action<Exception> failure, Action beforePresentation = null)
        {
            var owner = new GameObject("Optikist FSR presentation") { hideFlags = HideFlags.HideAndDontSave };
            var presenter = owner.AddComponent<Fsr31GameplayPresenter>();
            presenter._camera = owner.AddComponent<Camera>();
            presenter._camera.enabled = false; presenter._camera.cullingMask = 0;
            presenter._camera.clearFlags = CameraClearFlags.Nothing;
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
            _camera.enabled = true; // Prepared in Tick, before Unity enumerates frame cameras.
        }
        public void Arm(RenderTexture output, int frame)
            => _submission.Arm(output, frame, QualitySettings.activeColorSpace == ColorSpace.Linear);
        private void OnPreRender()
        {
            if (!_submission.Pending) return;
            try { _beforePresentation?.Invoke(); }
            catch (Exception error) { _failure(error); }
        }
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            try
            {
                if (!_submission.Pending) { Graphics.Blit(source, destination); return; }
                _submission.Submit(_camera, destination, Time.frameCount);
                Submitted?.Invoke(destination);
                _complete(Time.frameCount);
            }
            catch (Exception error) { _failure(error); }
        }
        public void Close()
        {
            if (_camera != null) _camera.enabled = false;
            _submission.DiscardPending();
            if (gameObject != null) Destroy(gameObject);
        }
    }
}
