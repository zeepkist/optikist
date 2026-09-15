#nullable disable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Optikist DX11 resources and submission lifetime. No camera hooks or per-frame readbacks.
    /// Record once, append every use of Output, then Seal on the same command buffer.
    /// Do not replay sealed command buffers. ConfirmSubmitted after execution, or after
    /// the camera has submitted all consumers. Retire only after detaching camera buffers.
    /// Poll TryRelease on the main thread; a false result retains all GPU resources.</summary>
    public sealed class Fsr31RenderSession : IDisposable
    {
        private readonly UpscalingContextDescription _description;
        private IUpscalingContext _context;
        private CommandBuffer _recording;
        private CommandBuffer _sealed;
        private bool _retiring, _released, _faulted;
        private bool _completionRequested;
        private volatile bool _completionDone, _completionError;
        private int _lastFrame = -1;
        private RenderTexture _hxColour, _hxOpaque;
        private RenderTexture _postProcessInput;
        public Fsr31InputPreparation Inputs { get; private set; }
        public RenderTexture Output { get; private set; }
        public RenderTexture OpaqueColour { get; private set; }
        public RenderTexture SceneColour { get; private set; }
        public RenderTexture PostProcessedColour { get; private set; }

        // Camera targets share the context's GPU retirement lifetime.
        public void EnsureCameraTargets()
        {
            RequireActive();
            if (IsSubmissionPending) throw new InvalidOperationException("Allocate camera targets between frames.");
            if (SceneColour == null) SceneColour = Target(Inputs.Width, Inputs.Height, false, "FSR camera colour/depth", 24);
            if (PostProcessedColour == null) PostProcessedColour = Target(Output.width, Output.height, false, "FSR post-processed output and UI", 24);
        }
        public UpscalingResetReason LastResetReason { get; private set; }
        public bool IsSubmissionPending => _recording != null || _sealed != null;
        private UpscalingResetReason _pendingReset = UpscalingResetReason.FirstFrame;

        public Fsr31RenderSession(Fsr31Backend backend, ComputeShader prepare, UpscalingContextDescription description)
        {
            if (backend == null) throw new ArgumentNullException(nameof(backend));
            if (!SystemInfo.supportsAsyncGPUReadback) throw new NotSupportedException("FSR render-session retirement requires Unity asynchronous GPU readback.");
            _description = description;
            try
            {
                _context = backend.CreateContext(description);
                Inputs = new Fsr31InputPreparation(prepare, _context.InputWidth, _context.InputHeight);
                Output = Target(description.OutputWidth, description.OutputHeight, true, "FSR reconstructed HDR");
                OpaqueColour = Target(Inputs.Width, Inputs.Height, false, "FSR opaque scene capture");
            }
            catch { ReleaseResources(); throw; }
        }
        public void ResetHistory(UpscalingResetReason reason)
        {
            RequireActive();
            if (IsSubmissionPending) throw new InvalidOperationException("Reset history before recording a frame.");
            _pendingReset |= reason;
        }
        public void Record(CommandBuffer commands, UpscalingFrame cameraFrame, bool gammaEncoded,
            bool depthIsAttachment, bool flipColour = false, bool flipDepth = false, bool flipMotion = false,
            UpscalingHxComposite hx = null, bool spatialReference = false)
        {
            RequireActive();
            if (_recording != null || _sealed != null) throw new InvalidOperationException("Submit or discard the previous recording first.");
            if (commands == null || cameraFrame == null) throw new ArgumentNullException();
            // Validate BEFORE any caller command-buffer mutation. Source handles remain caller-owned.
            Fsr31Backend.ValidateFrame(cameraFrame, _description, Inputs.Width, Inputs.Height, _lastFrame);
            if (cameraFrame.OpaqueColour.Equals(default(RenderTargetIdentifier))) throw new ArgumentException("Opaque scene colour is required.");
            if (hx != null)
            {
                if (hx.CameraId != cameraFrame.CameraId) throw new ArgumentException("Hx compositor belongs to another camera.");
                hx.Validate(out _); // Reject unsupported Hx before caller command-buffer mutation.
                if (_hxColour == null) _hxColour = Target(Inputs.Width, Inputs.Height, false, "FSR Hx full-scene colour");
                if (_hxOpaque == null) _hxOpaque = Target(Inputs.Width, Inputs.Height, false, "FSR Hx opaque reference");
            }
            var reset = cameraFrame.ResetReason | _pendingReset;
            if (_lastFrame >= 0 && cameraFrame.FrameId != _lastFrame + 1) reset |= UpscalingResetReason.Discontinuity;
            _recording = commands;
            try
            {
                var colour = cameraFrame.Colour; var opaque = cameraFrame.OpaqueColour;
                if (hx != null)
                {
                    hx.Record(commands, colour, _hxColour); hx.Record(commands, opaque, _hxOpaque);
                    colour = _hxColour; opaque = _hxOpaque;
                }
                Inputs.Record(commands, colour, opaque, cameraFrame.Depth, cameraFrame.Motion,
                    gammaEncoded, flipColour, flipDepth, flipMotion, depthIsAttachment);
                // Diagnostic only: same HDR/Hx/preparation/post-processing path,
                // no temporal reconstruction. Preserve GPU lifetime and frame checks.
                if (spatialReference) commands.Blit(Inputs.Colour, Output);
                else _context.Submit(commands, new UpscalingFrame
                {
                    CameraId = cameraFrame.CameraId, FrameId = cameraFrame.FrameId,
                    InputWidth = Inputs.Width, InputHeight = Inputs.Height, OutputWidth = Output.width, OutputHeight = Output.height,
                    Colour = Inputs.Colour, Depth = Inputs.Depth, Motion = Inputs.Motion, ReactiveMask = Inputs.Reactive, Output = Output,
                    ExposureScale = cameraFrame.ExposureScale, CameraNear = cameraFrame.CameraNear, CameraFar = cameraFrame.CameraFar,
                    VerticalFovRadians = cameraFrame.VerticalFovRadians, FrameTimeSeconds = cameraFrame.FrameTimeSeconds,
                    Jitter = cameraFrame.Jitter, ResetReason = reset,
                    View = cameraFrame.View, Projection = cameraFrame.Projection, UnjitteredProjection = cameraFrame.UnjitteredProjection,
                    PreviousView = cameraFrame.PreviousView, PreviousUnjitteredProjection = cameraFrame.PreviousUnjitteredProjection
                });
                LastResetReason = reset;
                _pendingReset = spatialReference ? UpscalingResetReason.Discontinuity : UpscalingResetReason.None;
                _lastFrame = cameraFrame.FrameId;
            }
            catch { _faulted = true; throw; } // Caller must discard the unsubmitted buffer, then retire this session.
        }
        public void Seal(CommandBuffer commands)
        {
            RequireActive();
            if (_recording == null || !ReferenceEquals(commands, _recording)) throw new InvalidOperationException("Seal requires this session's recording buffer.");
            _sealed = commands; _recording = null;
        }
        public RenderTexture PreparePostProcessInput(CommandBuffer commands, bool gammaProject)
        {
            RequireActive();
            if (_recording == null || !ReferenceEquals(commands, _recording))
                throw new InvalidOperationException("Prepare post-processing colour after recording, before sealing, on the same buffer.");
            if (!gammaProject) return Output;
            if (_postProcessInput == null) _postProcessInput = Target(Output.width, Output.height, true, "FSR gamma post-process input");
            Inputs.EncodePostProcess(commands, Output, _postProcessInput);
            return _postProcessInput;
        }
        /// <summary>Caller guarantees execution was queued and every Output consumer was submitted.
        /// This is a submission acknowledgement, not a GPU-completion claim.</summary>
        public void ConfirmSubmitted()
        {
            RequireActive();
            if (_sealed == null) throw new InvalidOperationException("No sealed recording to confirm.");
            _sealed = null;
        }
        /// <summary>Call only after the unsubmitted recording was cleared/discarded, never after execution.</summary>
        public void DiscardUnsubmitted()
        {
            if (_recording == null && _sealed == null) throw new InvalidOperationException("No recording to discard.");
            _recording = null; _sealed = null; _faulted = true;
        }
        public void RequestRetirement()
        {
            if (_recording != null || _sealed != null) throw new InvalidOperationException("Cannot retire work without submission or cancellation acknowledgement.");
            _retiring = true;
        }
        public bool TryRelease()
        {
            if (_released) return true;
            if (!_retiring) throw new InvalidOperationException("Request retirement after detaching all resource consumers.");
            if (!_completionRequested)
            {
                // DX11 Unity 2021.3 does not reliably provide GraphicsFence.passed.
                // Enqueue one 8-byte marker AFTER the last submitted frame, only on
                // retirement. No pixel data is consumed and no main-thread wait occurs.
                // Even cancelled FSR may have external opaque-capture consumers, so
                // never infer that resources are unused from the dispatch count.
                _completionRequested = true;
                try { AsyncGPUReadback.Request(Output, 0, 0, 1, 0, 1, 0, 1, request =>
                { _completionError = request.hasError; _completionDone = true; }); }
                catch { _completionError = true; _completionDone = true; throw; }
                return false;
            }
            if (_completionError) throw new InvalidOperationException("FSR retirement completion failed; resources retained. Do not unload shaders/library.");
            if (!_completionDone) return false;
            ReleaseResources(); return true;
        }
        public void Dispose()
        {
            RequestRetirement();
            if (!TryRelease()) throw new InvalidOperationException("GPU still references FSR resources; retain this session and poll TryRelease.");
        }
        private void RequireActive()
        {
            if (_released || _retiring) throw new ObjectDisposedException(nameof(Fsr31RenderSession));
            if (_faulted) throw new InvalidOperationException("FSR session faulted; discard unsubmitted work and retire it.");
        }
        private static RenderTexture Target(int width, int height, bool uav, string name, int depth = 0)
        {
            var target = new RenderTexture(width, height, depth, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = name, enableRandomWrite = uav };
            if (!target.Create()) { UnityEngine.Object.DestroyImmediate(target); throw new InvalidOperationException("FSR target allocation failed."); }
            return target;
        }
        private void ReleaseResources()
        {
            _context?.Dispose(); _context = null; Inputs?.Dispose(); Inputs = null;
            foreach (var target in new[] { Output, OpaqueColour, SceneColour, PostProcessedColour, _hxColour, _hxOpaque, _postProcessInput }) if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            _hxColour = _hxOpaque = null;
            _postProcessInput = null;
            Output = OpaqueColour = null; _released = true;
            SceneColour = PostProcessedColour = null;
        }
    }
}
