#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Experimental DX11 game binding. No default activation. Tick/settings
    /// belong to the caller; shipped-material motion and live visuals remain gates.</summary>
    public sealed class Fsr31GameplayRuntime : IUpscalingGameplayRuntime
    {
        // Device/unknown submission failures retain shader and context ownership
        // until process exit; no timeout-based free and no claimed crash recovery.
        private static readonly List<Fsr31GameplayRuntime> FaultedOwners = new List<Fsr31GameplayRuntime>();
        private readonly Fsr31CameraPipeline _pipeline;
        private readonly UpscalingGameResetSignals _resets;
        private Fsr31GameplayPresenter _presenter;
        private UpscalingUiCameraLease _ui;
        private UpscalingSkyCameraLease _sky;
        private readonly UpscalingCameraSetupThrottle _setupThrottle = new UpscalingCameraSetupThrottle();
        private Vector2 _preparedJitter;
        private UpscalingOutlineLease _outline;
        private UpscalingPostProcessDriver _driver;
        private UpscalingHxLateHook _late;
        private UpscalingHxComposite _hx;
        private UpscalingHxFrameState _hxState;
        private Camera _camera;
        private Behaviour _layer;
        private object _destination;
        private FieldInfo _contextField;
        private bool _closing, _closed, _faulted;
        private string _stage = "initialization";
        private int _lastAcquiredCamera;
        private int _lastHxWidth, _lastHxHeight;
        private UpscalingQuality _lastAcquiredQuality;
        private readonly CpuSamples _tickCpu = new CpuSamples(), _acquireCpu = new CpuSamples(), _recordCpu = new CpuSamples(), _uiCpu = new CpuSamples();
        private readonly CpuSamples _uiMaintenanceCpu = new CpuSamples();
        private readonly CpuSamples _uiIsolationCpu = new CpuSamples(), _uiHierarchyCpu = new CpuSamples();
        private float _nextPerformanceReport;
        private int _timingFrame = -1, _frameSamples;
        private double _frameSeconds;
        private Upscaler _timingBackend;
        private UpscalingQuality _timingQuality;
        private bool _timingReference, _hasTimingState;
        private int _attachmentErrors;
        private string _attachmentErrorStage;
        public string PerformanceStatus { get; private set; } = "Timing pending (CPU submission, not GPU time)";
        private sealed class CpuSamples
        {
            private long _total, _peak; private int _count;
            public void Add(long start)
            {
                AddElapsed(System.Diagnostics.Stopwatch.GetTimestamp() - start);
            }
            public void AddElapsed(long elapsed)
            {
                _total += elapsed; _peak = Math.Max(_peak, elapsed); _count++;
            }
            public string Drain(string name)
            {
                double scale = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                string text = name + " avg/peak=" + (_count == 0 ? 0 : _total * scale / _count).ToString("F2") + "/" + (_peak * scale).ToString("F2") + "ms";
                _total = _peak = 0; _count = 0; return text;
            }
            public void Clear() { _total = _peak = 0; _count = 0; }
        }
        public int AcquiredFrames { get; private set; }
        public Upscaler Requested { get; set; } = Upscaler.Off;
        public UpscalingQuality Quality { get; set; } = UpscalingQuality.Quality;
        private UpscalingQuality _frameQuality;
        public bool SpatialReference { get; set; }
        private bool _frameSpatialReference;
        public string Status { get; private set; } = "FSR Off";
        public int PresentedFrames { get; private set; }
        public UpscalingCameraFrame LastPresentedFrame { get; private set; }
        // Diagnostic consumers may enqueue bounded readbacks after submission;
        // normal runtime has no subscriber and performs no diagnostic readbacks.
        public event Action<Fsr31RenderSession, string> DiagnosticFramePresented;
        private int _lastPresented = -100;
        public bool Active => !_faulted && Requested == Upscaler.Fsr31 && _lastPresented >= Time.frameCount - 1;
        public Fsr31GameplayRuntime(string bundlePath, string sha256)
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                throw new NotSupportedException("Optikist gameplay FSR runtime is DX11 only.");
            _pipeline = new Fsr31CameraPipeline(Fsr31SessionOwner.Load(bundlePath, sha256));
            try { _resets = new UpscalingGameResetSignals(_pipeline.Invalidate); }
            catch { _pipeline.BeginShutdown(); _pipeline.TryFinishShutdown(); throw; }
            Application.logMessageReceivedThreaded += ObserveRenderError;
        }
        private void ObserveRenderError(string message, string stack, LogType type)
        {
            // Threaded callback only records evidence. Never call Unity APIs or
            // change GPU ownership here, and never suppress the original warning.
            if (Requested == Upscaler.Fsr31 && message != null && message.Contains("Dimensions of color surface does not match dimensions of depth surface"))
            {
                System.Threading.Interlocked.CompareExchange(ref _attachmentErrorStage, _stage, null);
                System.Threading.Interlocked.Increment(ref _attachmentErrors);
            }
        }
        public void Tick()
        {
            if (!_hasTimingState || _timingBackend != Requested || _timingQuality != Quality || _timingReference != SpatialReference)
            {
                _hasTimingState = true; _timingBackend = Requested; _timingQuality = Quality; _timingReference = SpatialReference;
                ResetPerformanceWindow();
            }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { TickCore(); }
            finally { _tickCpu.Add(start); }
            if (_timingFrame == Time.frameCount) return;
            _timingFrame = Time.frameCount;
            _frameSamples++; _frameSeconds += Time.unscaledDeltaTime;
            if (Time.realtimeSinceStartup < _nextPerformanceReport) return;
            _nextPerformanceReport = Time.realtimeSinceStartup + 5;
            PerformanceStatus = "Frame avg=" + (_frameSeconds * 1000 / _frameSamples).ToString("F2") + "ms; " +
                _tickCpu.Drain("maintenance") + "; " + _uiMaintenanceCpu.Drain("UI maintenance (included)") + "; " +
                _uiIsolationCpu.Drain("UI isolation (included)") + "; " + _uiHierarchyCpu.Drain("UI hierarchy (included)") + "; " +
                _acquireCpu.Drain("acquire") + "; " + _recordCpu.Drain("record") + "; " + _uiCpu.Drain("UI render");
            Debug.Log("Gameplay FSR timing: requested=" + Requested + ", active=" + Active + ", requestedQuality=" + Quality + ", frameQuality=" + _frameQuality + ", spatialReference=" + _frameSpatialReference + "; " + PerformanceStatus + "; CPU submission only, not GPU timings.");
            _frameSamples = 0; _frameSeconds = 0;
        }
        public void ResetPerformanceWindow()
        {
            _frameSamples = 0; _frameSeconds = 0;
            _timingFrame = Time.frameCount; // This delta belongs to the preceding state.
            _tickCpu.Clear(); _acquireCpu.Clear(); _recordCpu.Clear(); _uiCpu.Clear();
            _uiMaintenanceCpu.Clear();
            _uiIsolationCpu.Clear(); _uiHierarchyCpu.Clear();
            _nextPerformanceReport = Time.realtimeSinceStartup + 5;
            PerformanceStatus = "Timing warming up: hold one mode/quality for at least five seconds";
        }
        private void TickCore()
        {
            if (_closed || _faulted) return;
            try
            {
                if (_closing) { _closed = _pipeline.TryFinishShutdown(); return; }
                if (System.Threading.Volatile.Read(ref _attachmentErrors) != 0)
                    throw new InvalidOperationException("Native colour/depth attachment mismatch during FSR; observed CPU phase=" + _attachmentErrorStage + " (not GPU attribution); submission stopped. Preserve Player.log; restart required.");
                _pipeline.Poll();
                _sky?.Restore();
                _pipeline.CancelPreparedTarget();
                if (_driver?.Failure != null) throw _driver.Failure;
                if (_resets.Failure != null) throw _resets.Failure;
                var camera = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
                string reason = UpscalingGameCameraSelection.UnsupportedReason(camera, out var role);
                if (Requested != Upscaler.Fsr31 || reason.Length != 0)
                {
                    _setupThrottle.Reset();
                    Detach(); _pipeline.Deactivate();
                    Status = Requested == Upscaler.Off ? "FSR Off" : Requested != Upscaler.Fsr31 ? "Requested backend unavailable; vanilla active" : reason;
                    return;
                }
                if (_camera != camera)
                {
                    if (!_setupThrottle.Allow(camera, Time.realtimeSinceStartup)) return;
                    Detach(); _pipeline.Deactivate();
                    try { Attach(camera); }
                    catch (NotSupportedException error)
                    {
                        // No acquired frame: a setup rejection is not a GPU fault.
                        Detach(); Status = "FSR unavailable; vanilla active: " + error.Message; return;
                    }
                }
                if (_ui != null)
                {
                    long uiStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    try
                    {
                        _ui.Refresh(_presenter == null ? null : _presenter.GetComponent<Camera>());
                        _uiIsolationCpu.AddElapsed(_ui.LastIsolationTicks);
                        _uiHierarchyCpu.AddElapsed(_ui.LastHierarchyTicks);
                    }
                    catch (NotSupportedException error) { Detach(); _pipeline.Deactivate(); Status = "FSR unavailable; vanilla active: " + error.Message; return; }
                    finally { _uiMaintenanceCpu.Add(uiStart); }
                }
                if (_ui?.Camera != null) _ui.Camera.enabled = false;
                _presenter?.PrepareOrder(camera);
                if (_driver != null && _contextField.GetValue(_layer) is object context &&
                    context.GetType().GetProperty("camera").GetValue(context) as Camera == camera)
                {
                    _stage = "pre-render target preparation";
                    _frameQuality = Quality; // Later F11/settings changes apply at the next preparation boundary.
                    if (_frameSpatialReference != SpatialReference)
                        _pipeline.Invalidate(UpscalingResetReason.Discontinuity);
                    _frameSpatialReference = SpatialReference;
                    if (!_pipeline.PrepareTarget(camera, role, Requested, _frameQuality, restoreAutomaticAspect: true)) Status = _pipeline.UnavailableReason;
                    else
                    {
                        _preparedJitter = _frameSpatialReference ? Vector2.zero : _pipeline.PreparedJitter;
                        _sky?.Prepare(_pipeline.Session.SceneColour, _preparedJitter);
                    }
                }
            }
            catch (Exception error) { Fault(error); }
        }
        private void Attach(Camera camera)
        {
            if (camera.clearFlags == CameraClearFlags.Depth || camera.clearFlags == CameraClearFlags.Nothing)
            {
                var candidates = new List<Camera>();
                // Shipped v18 soapbox and Flying Camera prefabs use a child
                // CopyRect referencing their scene camera. Its transform inherits
                // the pose; LateUpdate copies FOV (and optionally clip planes).
                foreach (var binding in camera.GetComponentsInChildren<CopyRect>(true))
                    if (binding.isActiveAndEnabled && binding.otherCamera == camera)
                        candidates.Add(binding.thisCamera);
                // Retain compatibility with the older explicit sky follower.
                foreach (var binding in UnityEngine.Object.FindObjectsOfType<SkyboxCamera>())
                    if (binding.baseCamera == camera && binding.thisCamera != null && binding.thisCamera.isActiveAndEnabled)
                        candidates.Add(binding.thisCamera);
                var paired = UpscalingSkyCameraLease.SelectBoundCamera(camera, candidates);
                _sky = new UpscalingSkyCameraLease(camera, paired);
                Debug.Log("Gameplay FSR sky stack: sky=" + paired.GetInstanceID() + " -> scene=" + camera.GetInstanceID() +
                    "; bound candidates=" + candidates.Count + "; sky clip=" + paired.nearClipPlane + "/" + paired.farClipPlane +
                    "; shared scene target, matching jitter, depth-only gameplay clear preserved.");
            }
            _stage = "camera/Hx eligibility";
            Behaviour layer = null; Component hx = null;
            foreach (var component in camera.GetComponents<MonoBehaviour>())
            {
                if (component == null || !component.isActiveAndEnabled) continue;
                if (component.GetType().FullName == "UnityEngine.Rendering.PostProcessing.PostProcessLayer") layer = component;
                if (component.GetType().FullName == "HxVolumetricCamera") hx = component;
            }
            if (layer == null || hx == null) { Status = "Experimental binding requires active shipped post-processing and Hx; vanilla active"; return; }
            if ((bool)layer.GetType().GetField("finalBlitToCameraTarget").GetValue(layer))
            { Status = "Direct final-blit post-processing is unsupported; vanilla active"; return; }
            var composite = new UpscalingHxComposite(hx, camera);
            string reason = UpscalingImageEffectCompatibility.UnsupportedReason(camera, layer, composite);
            if (reason.Length != 0) { Status = reason; return; }
            _stage = "full-resolution UI routing";
            var canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
            _ui = new UpscalingUiCameraLease(camera, canvases);
            if (reason.Length == 0) reason = UpscalingUiCompatibility.UnsupportedReason(camera, canvases);
            if (reason.Length != 0) { _ui.Dispose(); _ui = null; Status = reason; return; }
            _camera = camera; _layer = layer; _hx = composite; _hxState = new UpscalingHxFrameState();
            _outline = new UpscalingOutlineLease(camera);
            _contextField = layer.GetType().GetField("m_CurrentContext", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_contextField == null) throw new NotSupportedException("Post-processing context field changed.");
            _stage = "callback hook installation";
            _driver = new UpscalingPostProcessDriver(layer, camera, Acquire, Record, Seal);
            _driver.IncludeEarlyHx(composite); // Own targets before either Hx or PP pre-cull, whichever runs first.
            _driver.AfterEarlyCull = () => {
                bool describe = _lastHxWidth != camera.pixelWidth || _lastHxHeight != camera.pixelHeight;
                string attachments = composite.ValidateAttachments(describe);
                if (describe) Debug.Log("Gameplay FSR Hx attachment contract: " + attachments);
                _lastHxWidth = camera.pixelWidth; _lastHxHeight = camera.pixelHeight;
            };
            _late = new UpscalingHxLateHook(hx, layer, ConsumeHx, ConfirmHx, () => _hxState.Pending);
            _late.AfterBypass = Present;
            if (_ui.Camera != null) _ui.Camera.enabled = false;
            _presenter = Fsr31GameplayPresenter.Create(camera, CompletePresentation, Fault, BeforePresentation);
            _presenter.IdlePresentation = RenderUi;
            _presenter.BeforeSubmit = () => RenderUi(_pipeline.Session.PostProcessedColour);
            Debug.Log("Gameplay FSR routing ready: camera=" + camera.GetInstanceID() + ", UI camera=" + (_ui.Camera == null ? "not required" : _ui.Camera.GetInstanceID().ToString()));
            Debug.Log("Gameplay FSR outline sizing: " + (_outline.Present ? "shipped UnityOutlineFX cache follows scene depth" : "no UnityOutlineFX component"));
            Status = "FSR awaiting eligible camera frame";
        }
        private bool Acquire(int frame)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { return AcquireCore(frame); }
            finally { _acquireCpu.Add(start); }
        }
        private bool AcquireCore(int frame)
        {
            _stage = "pre-cull acquisition";
            if (Requested != Upscaler.Fsr31 || _pipeline.PreparedTarget == null) { _pipeline.CancelPreparedTarget(); _outline?.Restore(); return false; }
            _sky?.RequireRendered(frame);
            string reason = UpscalingGameCameraSelection.UnsupportedReason(_camera, out var role, _pipeline.PreparedTarget);
            if (reason.Length == 0) reason = UpscalingUiCompatibility.UnsupportedReason(_camera, UnityEngine.Object.FindObjectsOfType<Canvas>(), _ui?.Camera);
            if (reason.Length == 0)
            {
                try { reason = UpscalingImageEffectCompatibility.UnsupportedReason(_camera, _layer, _hx); }
                catch (NotSupportedException error) { reason = error.Message; }
            }
            if (reason.Length != 0) { _pipeline.CancelPreparedTarget(); _outline?.Restore(); Status = reason; return false; }
            object context = _contextField.GetValue(_layer);
            if (context == null || context.GetType().GetProperty("camera").GetValue(context) as Camera != _camera)
            { _pipeline.CancelPreparedTarget(); _outline?.Restore(); Status = "Post-processing context not initialized; vanilla active"; return false; }
            if (!_pipeline.Begin(_camera, role, Requested, _frameQuality, _resets.SceneGeneration, frame, true,
                _driver.Contract, _layer, context, explicitJitter: _preparedJitter)) { _outline?.Restore(); Status = _pipeline.UnavailableReason; return false; }
            _outline?.Prepare(_pipeline.Session.SceneColour);
            AcquiredFrames++;
            int cameraId = _camera.GetInstanceID();
            if (AcquiredFrames == 1 || cameraId != _lastAcquiredCamera || _frameQuality != _lastAcquiredQuality)
            {
                Debug.Log("Gameplay FSR acquired: camera=" + cameraId + ", role=" + role + ", quality=" + _frameQuality + ", input=" + _pipeline.Session.Inputs.Width + "x" + _pipeline.Session.Inputs.Height + ", output=" + _pipeline.Session.Output.width + "x" + _pipeline.Session.Output.height);
                Debug.Log("Gameplay FSR attachment state: path=" + _camera.actualRenderingPath + ", HDR=" + _camera.allowHDR + ", depth=" + _camera.depthTextureMode + ", outline rebuilds=" + (_outline?.RebuildCount ?? 0));
                foreach (CameraEvent cameraEvent in Enum.GetValues(typeof(CameraEvent)))
                    foreach (var buffer in _camera.GetCommandBuffers(cameraEvent))
                        Debug.Log("Gameplay FSR camera buffer: " + cameraEvent + " / " + buffer.name + " / " + buffer.sizeInBytes + " bytes");
            }
            _lastAcquiredCamera = cameraId; _lastAcquiredQuality = _frameQuality;
            return true;
        }
        private IDisposable Record(object context)
        {
            _stage = "temporal recording";
            var commands = (CommandBuffer)context.GetType().GetProperty("command").GetValue(context);
            _destination = context.GetType().GetProperty("destination").GetValue(context);
            if (_camera.projectionMatrix != _pipeline.Frame.JitteredProjection)
                throw new InvalidOperationException("Another camera effect changed FSR projection after acquisition.");
            return new UpscalingPostProcessTransaction(_driver.Contract, _driver.TemporalHook, context,
                _pipeline.Session.PostProcessedColour, (buffer, source) => {
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { _pipeline.Record(buffer, source, QualitySettings.activeColorSpace == ColorSpace.Gamma, _hx, _frameSpatialReference); }
                    finally { _recordCpu.Add(start); }
                    _hxState.Record(Time.frameCount);
                    return _pipeline.Session.PreparePostProcessInput(buffer, QualitySettings.activeColorSpace == ColorSpace.Gamma);
                });
        }
        private void Seal(object context)
        {
            var commands = (CommandBuffer)context.GetType().GetProperty("command").GetValue(context);
            // Preserve the legacy low-resolution image chain for Hx's late bypass;
            // final presentation uses the retained full-resolution post-process output.
            commands.Blit(_pipeline.Session.PostProcessedColour, (RenderTargetIdentifier)_destination);
            _pipeline.Seal(commands);
        }
        private void ConfirmHx(int frame)
        {
            try { if (_hxState.Pending) _hxState.ConfirmPostProcessingSubmitted(frame); }
            catch (Exception error) { Fault(error); }
        }
        private bool ConsumeHx(int frame)
        {
            try { return _hxState.ConsumeLate(frame); }
            catch (Exception error) { Fault(error); return false; }
        }
        private void Present(int frame)
        {
            _stage = "full-resolution presentation";
            try
            {
                var session = _pipeline.Session;
                // Do not change targetTexture inside the scene's OnRenderImage:
                // Unity still has to finish its implicit colour/depth target copy.
                // Presenter pre-cull restores it after the complete scene camera.
                _presenter.Arm(session.PostProcessedColour, frame);
            }
            catch (Exception error) { Fault(error); }
        }
        private void BeforePresentation()
        {
            _stage = "scene target restoration";
            _pipeline.RestoreForPresentation();
            _sky?.Restore();
        }
        private void RenderUi(RenderTexture target)
        {
            if (_ui?.Camera == null) return;
            _stage = "explicit full-resolution UI";
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fsr31GameplayUiComposition.Render(_ui.Camera, target); }
            finally { _uiCpu.Add(start); }
        }
        private void CompletePresentation(int frame)
        {
            LastPresentedFrame = _pipeline.Frame;
            _pipeline.ConfirmSubmitted(); _driver.ConfirmFrameCompleted(frame);
            _stage = "presentation complete";
            PresentedFrames++;
            _lastPresented = frame;
            if (PresentedFrames == 1 || PresentedFrames % 300 == 0)
                Debug.Log("Gameplay FSR presented: frames=" + PresentedFrames + ", quality=" + _frameQuality + ", spatialReference=" + _frameSpatialReference + ", camera=" + _camera.GetInstanceID());
            var session = _pipeline.Session;
            Status = (_frameSpatialReference ? "SPATIAL REFERENCE (NOT FSR)" : "FSR 3.1") + " / DX11 / " + _frameQuality + " / " + session.Inputs.Width + "x" + session.Inputs.Height + " -> " + session.Output.width + "x" + session.Output.height;
            try { DiagnosticFramePresented?.Invoke(session, Status); }
            catch (Exception error) { Debug.LogWarning("FSR diagnostic observer failed: " + error.Message); }
        }
        private void Detach()
        {
            _sky?.Dispose(); _sky = null;
            _pipeline.CancelPreparedTarget();
            _late?.Dispose(); _late = null; _driver?.Dispose(); _driver = null;
            _presenter?.Close(); _presenter = null;
            _outline?.Dispose(); _outline = null;
            _ui?.Dispose(); _ui = null;
            _camera = null; _layer = null; _hx = null;
        }
        private void Fault(Exception error)
        {
            if (_faulted) return;
            _faulted = true; Status = "FSR stopped during " + _stage + "; resources retained until exit: " + error.Message;
            Application.logMessageReceivedThreaded -= ObserveRenderError;
            FaultedOwners.Add(this);
            try { _presenter?.Close(); _late?.DetachRetainingResources(); _driver?.DetachRetainingResources(); }
            finally { _sky?.Dispose(); _sky = null; _pipeline.DetachRetainingResources(); _outline?.Dispose(); _outline = null; _ui?.Dispose(); _ui = null; _resets.Dispose(); }
            Debug.LogException(error);
        }
        public void BeginShutdown()
        {
            if (_closed || _closing || _faulted) return;
            Application.logMessageReceivedThreaded -= ObserveRenderError;
            try { Detach(); _resets.Dispose(); _pipeline.BeginShutdown(); _closing = true; Tick(); }
            catch (Exception error) { Fault(error); }
        }
        public bool ShutdownComplete => _closed || _faulted;
    }
}
