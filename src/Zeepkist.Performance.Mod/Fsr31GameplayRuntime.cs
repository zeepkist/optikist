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
    public sealed class Fsr31GameplayRuntime
    {
        // Device/unknown submission failures retain shader and context ownership
        // until process exit; no timeout-based free and no claimed crash recovery.
        private static readonly List<Fsr31GameplayRuntime> FaultedOwners = new List<Fsr31GameplayRuntime>();
        private readonly Fsr31CameraPipeline _pipeline;
        private readonly UpscalingGameResetSignals _resets;
        private Fsr31GameplayPresenter _presenter;
        private UpscalingUiCameraLease _ui;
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
        private UpscalingQuality _lastAcquiredQuality;
        public int AcquiredFrames { get; private set; }
        public Upscaler Requested { get; set; } = Upscaler.Off;
        public UpscalingQuality Quality { get; set; } = UpscalingQuality.Quality;
        public string Status { get; private set; } = "FSR Off";
        public int PresentedFrames { get; private set; }
        private int _lastPresented = -100;
        public bool Active => !_faulted && Requested == Upscaler.Fsr31 && _lastPresented >= Time.frameCount - 1;
        public Fsr31GameplayRuntime(string bundlePath, string sha256)
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                throw new NotSupportedException("Optikist gameplay FSR runtime is DX11 only.");
            _pipeline = new Fsr31CameraPipeline(Fsr31SessionOwner.Load(bundlePath, sha256));
            try { _resets = new UpscalingGameResetSignals(_pipeline.Invalidate); }
            catch { _pipeline.BeginShutdown(); _pipeline.TryFinishShutdown(); throw; }
        }
        public void Tick()
        {
            if (_closed || _faulted) return;
            try
            {
                if (_closing) { _closed = _pipeline.TryFinishShutdown(); return; }
                _pipeline.Poll();
                if (_driver?.Failure != null) throw _driver.Failure;
                if (_resets.Failure != null) throw _resets.Failure;
                var camera = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
                string reason = UpscalingGameCameraSelection.UnsupportedReason(camera, out _);
                if (Requested != Upscaler.Fsr31 || reason.Length != 0)
                {
                    Detach(); _pipeline.Deactivate();
                    Status = Requested == Upscaler.Off ? "FSR Off" : Requested != Upscaler.Fsr31 ? "Requested backend unavailable; vanilla active" : reason;
                    return;
                }
                if (_camera != camera)
                {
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
                    try { _ui.Refresh(_presenter == null ? null : _presenter.GetComponent<Camera>()); }
                    catch (NotSupportedException error) { Detach(); _pipeline.Deactivate(); Status = "FSR unavailable; vanilla active: " + error.Message; return; }
                }
                _presenter?.PrepareOrder(camera);
            }
            catch (Exception error) { Fault(error); }
        }
        private void Attach(Camera camera)
        {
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
            _ui = new UpscalingUiCameraLease(camera, UnityEngine.Object.FindObjectsOfType<Canvas>());
            if (reason.Length == 0) reason = UpscalingUiCompatibility.UnsupportedReason(camera, UnityEngine.Object.FindObjectsOfType<Canvas>());
            if (reason.Length != 0) { _ui.Dispose(); _ui = null; Status = reason; return; }
            _camera = camera; _layer = layer; _hx = composite; _hxState = new UpscalingHxFrameState();
            _contextField = layer.GetType().GetField("m_CurrentContext", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_contextField == null) throw new NotSupportedException("Post-processing context field changed.");
            _stage = "callback hook installation";
            _driver = new UpscalingPostProcessDriver(layer, camera, Acquire, Record, Seal);
            _driver.IncludeEarlyHx(composite); // Own targets before either Hx or PP pre-cull, whichever runs first.
            _late = new UpscalingHxLateHook(hx, layer, ConsumeHx, ConfirmHx, () => _hxState.Pending);
            _late.AfterBypass = Present;
            _presenter = Fsr31GameplayPresenter.Create(camera, CompletePresentation, Fault, _pipeline.RestoreForPresentation);
            Debug.Log("Gameplay FSR routing ready: camera=" + camera.GetInstanceID() + ", UI camera=" + (_ui.Camera == null ? "not required" : _ui.Camera.GetInstanceID().ToString()));
            Status = "FSR awaiting eligible camera frame";
        }
        private bool Acquire(int frame)
        {
            _stage = "pre-cull acquisition";
            if (Requested != Upscaler.Fsr31) return false;
            string reason = UpscalingGameCameraSelection.UnsupportedReason(_camera, out var role);
            if (reason.Length == 0) reason = UpscalingUiCompatibility.UnsupportedReason(_camera, UnityEngine.Object.FindObjectsOfType<Canvas>());
            if (reason.Length == 0)
            {
                try { reason = UpscalingImageEffectCompatibility.UnsupportedReason(_camera, _layer, _hx); }
                catch (NotSupportedException error) { reason = error.Message; }
            }
            if (reason.Length != 0) { Status = reason; return false; }
            object context = _contextField.GetValue(_layer);
            if (context == null || context.GetType().GetProperty("camera").GetValue(context) as Camera != _camera)
            { Status = "Post-processing context not initialized; vanilla active"; return false; }
            if (!_pipeline.Begin(_camera, role, Requested, Quality, _resets.SceneGeneration, frame, true,
                _driver.Contract, _layer, context)) { Status = _pipeline.UnavailableReason; return false; }
            AcquiredFrames++;
            int cameraId = _camera.GetInstanceID();
            if (AcquiredFrames == 1 || cameraId != _lastAcquiredCamera || Quality != _lastAcquiredQuality)
                Debug.Log("Gameplay FSR acquired: camera=" + cameraId + ", role=" + role + ", quality=" + Quality + ", input=" + _pipeline.Session.Inputs.Width + "x" + _pipeline.Session.Inputs.Height + ", output=" + _pipeline.Session.Output.width + "x" + _pipeline.Session.Output.height);
            _lastAcquiredCamera = cameraId; _lastAcquiredQuality = Quality;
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
                    _pipeline.Record(buffer, source, QualitySettings.activeColorSpace == ColorSpace.Gamma, _hx);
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
                // Presenter pre-render restores it after the complete scene camera.
                _presenter.Arm(session.PostProcessedColour, frame);
            }
            catch (Exception error) { Fault(error); }
        }
        private void CompletePresentation(int frame)
        {
            _pipeline.ConfirmSubmitted(); _driver.ConfirmFrameCompleted(frame);
            PresentedFrames++;
            _lastPresented = frame;
            if (PresentedFrames == 1 || PresentedFrames % 300 == 0)
                Debug.Log("Gameplay FSR presented: frames=" + PresentedFrames + ", quality=" + Quality + ", camera=" + _camera.GetInstanceID());
            var session = _pipeline.Session;
            Status = "FSR 3.1 / DX11 / " + Quality + " / " + session.Inputs.Width + "x" + session.Inputs.Height + " -> " + session.Output.width + "x" + session.Output.height;
        }
        private void Detach()
        {
            _late?.Dispose(); _late = null; _driver?.Dispose(); _driver = null;
            _presenter?.Close(); _presenter = null;
            _ui?.Dispose(); _ui = null;
            _camera = null; _layer = null; _hx = null;
        }
        private void Fault(Exception error)
        {
            if (_faulted) return;
            _faulted = true; Status = "FSR stopped during " + _stage + "; resources retained until exit: " + error.Message;
            FaultedOwners.Add(this);
            try { _presenter?.Close(); _late?.DetachRetainingResources(); _driver?.DetachRetainingResources(); }
            finally { _pipeline.DetachRetainingResources(); _ui?.Dispose(); _ui = null; _resets.Dispose(); }
            Debug.LogException(error);
        }
        public void BeginShutdown()
        {
            if (_closed || _closing || _faulted) return;
            try { Detach(); _resets.Dispose(); _pipeline.BeginShutdown(); _closing = true; Tick(); }
            catch (Exception error) { Fault(error); }
        }
        public bool ShutdownComplete => _closed || _faulted;
    }
}
