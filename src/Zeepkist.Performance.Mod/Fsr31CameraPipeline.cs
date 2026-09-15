#nullable disable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Explicit main-thread camera/frame owner. Begin before culling;
    /// acknowledge submission after the final output consumer. No global callbacks,
    /// game camera selection, readbacks or backend substitution.</summary>
    public sealed class Fsr31CameraPipeline
    {
        private readonly Fsr31SessionOwner _owner;
        private readonly UpscalingCameraCoordinator _camera = new UpscalingCameraCoordinator();
        private Camera _attached;
        private CommandBuffer _opaque;
        private IDisposable _aa;
        private UpscalingCameraFrame _frame;
        private UpscalingHistoryKey _history;
        private bool _hasHistory, _recorded, _closing, _awaitingPresentation;
        private UpscalingResetReason _reset;
        private int _jitterIndex;
        private Vector3 _previousPosition, _framePosition;
        private Quaternion _previousRotation, _frameRotation;
        private Camera _preparedCamera;
        private RenderTexture _preparedTarget;
        private Vector2Int _preparedSize;
        private Upscaler _preparedBackend;
        private UpscalingQuality _preparedQuality;
        private Camera _aspectCamera;
        private float _originalAspect;
        private bool _restoreAutomaticAspect;
        public RenderTexture PreparedTarget => _preparedTarget;
        public Vector2 PreparedJitter => _preparedTarget == null ? throw new InvalidOperationException("No prepared target.") :
            Jitter(_jitterIndex, Session.Inputs.Width, Session.Output.width);
        private double _previousTime, _frameTime;
        public Fsr31RenderSession Session => _owner.Active;
        public bool IsFrameActive => _camera.IsFrameActive || _awaitingPresentation;
        public string UnavailableReason => _owner.UnavailableReason;
        public UpscalingCameraFrame Frame => IsFrameActive ? _frame : throw new InvalidOperationException("No camera frame.");
        public Fsr31CameraPipeline(Fsr31SessionOwner owner) { _owner = owner ?? throw new ArgumentNullException(nameof(owner)); }

        // Select attachments before Unity enumerates cameras. Matrices/history are
        // deliberately untouched here; final camera controllers run before Begin.
        public bool PrepareTarget(Camera camera, UpscalingCameraRole role, Upscaler requested,
            UpscalingQuality quality, Vector2Int? presentationSize = null, bool restoreAutomaticAspect = false)
        {
            if (_closing || IsFrameActive) throw new InvalidOperationException("Prepare targets only between camera frames.");
            CancelPreparedTarget();
            string reason = UpscalingCameraCoordinator.UnsupportedReason(camera, role);
            if (reason.Length != 0) throw new NotSupportedException(reason);
            var size = presentationSize ?? new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            if (!_owner.ApplyAtFrameBoundary(requested, new UpscalingContextDescription(camera.GetInstanceID(), size.x, size.y, quality))) return false;
            Session.EnsureCameraTargets();
            _preparedCamera = camera; _preparedTarget = Session.SceneColour;
            _preparedSize = size; _preparedBackend = requested; _preparedQuality = quality;
            _aspectCamera = camera; _originalAspect = camera.aspect; _restoreAutomaticAspect = restoreAutomaticAspect;
            // Odd rounded input dimensions must not change the scene's aspect.
            camera.aspect = _originalAspect;
            try { camera.targetTexture = _preparedTarget; }
            catch { CancelPreparedTarget(); throw; }
            return true;
        }
        public void CancelPreparedTarget()
        {
            if (_preparedCamera != null && _preparedCamera.targetTexture == _preparedTarget)
                _preparedCamera.targetTexture = null;
            _preparedCamera = null; _preparedTarget = null;
            if (!IsFrameActive) RestoreAspect();
        }
        private void RestoreAspect()
        {
            if (_aspectCamera != null)
            {
                if (_restoreAutomaticAspect) _aspectCamera.ResetAspect();
                else _aspectCamera.aspect = _originalAspect;
            }
            _aspectCamera = null;
        }

        public bool Begin(Camera camera, UpscalingCameraRole role, Upscaler requested,
            UpscalingQuality quality, int sceneGeneration, int frameId, bool restoreAutomaticProjection,
            UpscalingPostProcessContract contract = null, Component layer = null, object context = null,
            Vector2? explicitJitter = null, Vector2Int? presentationSize = null, double? timestampSeconds = null)
        {
            if (_closing) throw new ObjectDisposedException(nameof(Fsr31CameraPipeline));
            if (IsFrameActive) throw new InvalidOperationException("Finish the previous frame before camera/settings changes.");
            DetachCapture();
            bool prepared = _preparedCamera != null;
            if (prepared && (_preparedCamera != camera || _preparedBackend != requested || _preparedQuality != quality))
                throw new InvalidOperationException("Prepared camera/settings changed before culling.");
            string unsupported = UpscalingCameraCoordinator.UnsupportedReason(camera, role, prepared ? _preparedTarget : null);
            if (unsupported.Length != 0) throw new NotSupportedException(unsupported);
            if (camera.orthographic) throw new NotSupportedException("FSR camera pipeline currently requires perspective projection.");
            // A separate validated presenter can own full-resolution output (e.g.
            // a window-size harness). Otherwise the camera display is authoritative.
            var output = prepared ? _preparedSize : presentationSize ?? new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            var key = new UpscalingHistoryKey(camera.GetInstanceID(), sceneGeneration, output.x,
                output.y, requested, quality);
            var reset = _reset | (_hasHistory ? key.Compare(_history) : UpscalingResetReason.FirstFrame);
            _framePosition = camera.transform.position; _frameRotation = camera.transform.rotation;
            _frameTime = timestampSeconds ?? Time.realtimeSinceStartupAsDouble;
            if (double.IsNaN(_frameTime) || double.IsInfinity(_frameTime)) throw new ArgumentException("Finite frame timestamp required.");
            if (_hasHistory && UpscalingPolicy.IsCameraDiscontinuity(_frameTime - _previousTime,
                (_framePosition - _previousPosition).sqrMagnitude, Quaternion.Angle(_frameRotation, _previousRotation)))
                reset |= UpscalingResetReason.Discontinuity;
            if (!_owner.ApplyAtFrameBoundary(requested, new UpscalingContextDescription(key.CameraId, key.Width, key.Height, quality)))
            { CancelPreparedTarget(); _hasHistory = false; return false; }
            try
            {
                Session.EnsureCameraTargets();
                if (reset != UpscalingResetReason.None) { _camera.InvalidateHistory(); _jitterIndex = 0; }
                if (contract != null) _aa = contract.SuspendAntialiasing(layer, context);
                var jitter = explicitJitter ?? Jitter(_jitterIndex, Session.Inputs.Width, key.Width);
                _frame = _camera.BeginFrame(camera, role, Session.SceneColour, jitter, restoreAutomaticProjection, frameId, prepared, output);
                _preparedCamera = null; _preparedTarget = null; // Coordinator now owns exact restoration.
                if (_frame.ResetHistory) reset |= UpscalingResetReason.Discontinuity;
                if (reset != UpscalingResetReason.None) Session.ResetHistory(reset);
                _opaque = new CommandBuffer { name = "Optikist FSR opaque colour before transparency" };
                _opaque.Blit(BuiltinRenderTextureType.CameraTarget, Session.OpaqueColour);
                _attached = camera;
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _opaque);
                _history = key; _recorded = false; _reset = UpscalingResetReason.None;
                return true;
            }
            catch { Restore(false); throw; }
        }

        public void Record(CommandBuffer commands, RenderTargetIdentifier colour, bool gammaEncoded,
            UpscalingHxComposite hx = null, bool spatialReference = false)
        {
            if (!IsFrameActive || _recorded) throw new InvalidOperationException("Record exactly once per owned camera frame.");
            Session.Record(commands, new UpscalingFrame {
                CameraId = _frame.CameraId, FrameId = _frame.FrameId,
                InputWidth = Session.Inputs.Width, InputHeight = Session.Inputs.Height,
                OutputWidth = Session.Output.width, OutputHeight = Session.Output.height,
                Colour = colour, OpaqueColour = Session.OpaqueColour,
                Depth = BuiltinRenderTextureType.CameraTarget, Motion = BuiltinRenderTextureType.MotionVectors,
                Output = Session.Output, Jitter = _frame.JitterPixels,
                View = _frame.View, Projection = _frame.JitteredProjection,
                UnjitteredProjection = _frame.UnjitteredProjection, PreviousView = _frame.PreviousView,
                PreviousUnjitteredProjection = _frame.PreviousProjection,
                CameraNear = _attached.nearClipPlane, CameraFar = _attached.farClipPlane,
                VerticalFovRadians = _attached.fieldOfView * Mathf.Deg2Rad,
                FrameTimeSeconds = Mathf.Max(.0001f, Time.unscaledDeltaTime)
            }, gammaEncoded, depthIsAttachment: true, hx: hx, spatialReference: spatialReference);
            _recorded = true;
        }
        public void Seal(CommandBuffer commands)
        {
            if (!IsFrameActive || !_recorded) throw new InvalidOperationException("No recorded camera frame to seal.");
            Session.Seal(commands);
        }
        public void ConfirmSubmitted()
        {
            if (!IsFrameActive || !_recorded) throw new InvalidOperationException("No rendered camera frame to acknowledge.");
            Session.ConfirmSubmitted();
            _previousPosition = _framePosition; _previousRotation = _frameRotation; _previousTime = _frameTime;
            _hasHistory = true; _jitterIndex = (_jitterIndex + 1) % PhaseCount(Session.Inputs.Width, Session.Output.width);
            Restore(true);
        }
        // Hx/scene callbacks have finished. Restore the real camera target before
        // backbuffer/UI presentation, but keep submission pending until that copy.
        public void RestoreForPresentation()
        {
            if (Camera.current != null && Camera.current.GetInstanceID() == Frame.CameraId)
                throw new InvalidOperationException("Scene target restoration must run after the scene camera finishes rendering.");
            if (!_camera.IsFrameActive || !_recorded || !Session.IsSubmissionPending)
                throw new InvalidOperationException("No recorded camera frame awaiting presentation.");
            DetachCapture(); _camera.CompleteFrame();
            RestoreAspect();
            _aa?.Dispose(); _aa = null; _awaitingPresentation = true;
        }
        public void DetachRetainingResources()
        {
            // Unknown GPU state is never cancellation or permission to release.
            Restore(false); _closing = true;
        }
        // Clear/discard every unsubmitted buffer first. Not valid for unknown
        // submission state or device loss; those require retaining the resources.
        public void CancelUnsubmitted()
        {
            if (!IsFrameActive) throw new InvalidOperationException("No camera frame to cancel.");
            if (_awaitingPresentation) throw new InvalidOperationException("Already rendered scene cannot be cancelled as unsubmitted.");
            if (Session.IsSubmissionPending) Session.DiscardUnsubmitted();
            Restore(false);
            _owner.ApplyAtFrameBoundary(Upscaler.Off, new UpscalingContextDescription(1, 1, 1, UpscalingQuality.Quality));
        }
        public void Invalidate(UpscalingResetReason reason) { _reset |= reason; _camera.InvalidateHistory(); }
        public void Poll() => _owner.Poll();
        public void Deactivate()
        {
            CancelPreparedTarget();
            if (IsFrameActive) throw new InvalidOperationException("Finish presentation before deactivation.");
            DetachCapture(); _hasHistory = false;
            _owner.ApplyAtFrameBoundary(Upscaler.Off, new UpscalingContextDescription(1, 1, 1, UpscalingQuality.Quality));
        }
        public void BeginShutdown()
        {
            CancelPreparedTarget();
            if (IsFrameActive) throw new InvalidOperationException("Acknowledge or explicitly cancel before shutdown.");
            DetachCapture(); _owner.BeginShutdown(); _closing = true;
        }
        public bool TryFinishShutdown() => _owner.TryFinishShutdown();
        private void Restore(bool complete)
        {
            CancelPreparedTarget();
            try { DetachCapture(); if (complete) { if (_camera.IsFrameActive) _camera.CompleteFrame(); } else { _hasHistory = false; _camera.AbortFrame(); } }
            finally { RestoreAspect(); _aa?.Dispose(); _aa = null; _recorded = false; _awaitingPresentation = false; }
        }
        private void DetachCapture()
        {
            if (_opaque == null) return;
            if (_attached != null) _attached.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _opaque);
            _opaque.Dispose(); _opaque = null; _attached = null;
        }
        public static int PhaseCount(int inputWidth, int outputWidth)
        {
            if (inputWidth < 1 || outputWidth < inputWidth) throw new ArgumentOutOfRangeException();
            double ratio = (double)outputWidth / inputWidth;
            return checked((int)(8 * ratio * ratio));
        }
        public static Vector2 Jitter(int index, int inputWidth, int outputWidth)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            int sample = index % PhaseCount(inputWidth, outputWidth) + 1;
            return new Vector2(UpscalingPolicy.Halton(sample, 2) - .5f, UpscalingPolicy.Halton(sample, 3) - .5f);
        }
    }
}
