using System;
using System.Collections;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

[BepInPlugin("zeepcentraal.gatea.fsrprobe", "Gate A FSR reconstruction", "0.8.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private bool _enabled;
    private bool _gpuPassed;
    private Fsr31GameplayRuntime? _gameplay;
    private string _lastGameplayStatus = "";
    private HxPostProcessingTrial? _hxLease;
    private Camera? _hxCamera;
    private string _batch = "Startup GPU batch pending";
    private string _trialReason = "";
    private GUIStyle? _label;
    // A diagnostic/device failure is not evidence of GPU completion. Do not unload
    // the bundle on that path; retain it until process exit instead of forcing cleanup.
    private Fsr31ShaderBundle? _failedBundle;
    private void OnGUI()
    {
        if (!_enabled) return;
        if (_label == null) _label = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, wordWrap = true };
        Color old = GUI.color;
        try
        {
            GUI.Box(new Rect(12, 12, 780, 142), GUIContent.none);
            GUI.color = _hxLease == null ? Color.white : Color.yellow;
            GUI.Label(new Rect(22, 18, 750, 28), _gameplay?.Active == true ? "Gate A: FSR ACTIVE — F10 disables; F11 quality" : _gameplay?.Requested == Upscaler.Fsr31 ? "Gate A: FSR INACTIVE / REQUESTED — see reason below" : _hxLease == null ? "Gate A: VANILLA — F10 FSR trial" : "Gate A: HX ONLY — NOT FSR — F9 restores vanilla", _label);
            GUI.Label(new Rect(22, 46, 750, 42), (_gameplay?.Status ?? "FSR Off") + " — F10: FSR on/off; F11: quality");
            GUI.Label(new Rect(22, 88, 750, 56), _batch + "; FSR acquired/presented=" + (_gameplay?.AcquiredFrames ?? 0) + "/" + (_gameplay?.PresentedFrames ?? 0) + (_hxLease == null ? "" : "; Hx frames=" + _hxLease.CompletedFrames) + (_trialReason.Length == 0 ? "" : "\n" + _trialReason));
        }
        finally { GUI.color = old; }
    }
    private void Update()
    {
        _gameplay?.Tick();
        if (_gameplay != null && _gameplay.Status != _lastGameplayStatus)
        { _lastGameplayStatus = _gameplay.Status; Logger.LogInfo("Gameplay FSR: " + _lastGameplayStatus); }
        if (!_enabled || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) return;
        if (Input.GetKeyDown(KeyCode.F10))
        {
            if (!_gpuPassed) { _trialReason = "FSR requires successful startup GPU batch first."; return; }
            RestoreHx();
            try
            {
                if (_gameplay == null)
                {
                    string path = Path.Combine(Path.GetDirectoryName(Info.Location)!, "ZeepCentraal.Optikist.upscaling");
                    _gameplay = new Fsr31GameplayRuntime(path, File.ReadAllText(path + ".sha256").Trim());
                }
                _gameplay.Requested = _gameplay.Requested == Upscaler.Fsr31 ? Upscaler.Off : Upscaler.Fsr31;
                _gameplay.Tick(); _trialReason = "";
            }
            catch (Exception error) { _trialReason = error.Message; Logger.LogError(error); }
            return;
        }
        if (Input.GetKeyDown(KeyCode.F11) && _gameplay != null)
            _gameplay.Quality = (UpscalingQuality)(((int)_gameplay.Quality + 1) % 3);
        bool toggle = Input.GetKeyDown(KeyCode.F9);
        if (toggle && _gameplay != null) { _gameplay.Requested = Upscaler.Off; _gameplay.Tick(); }
        if (_hxLease != null && _hxLease.FailureReason != null)
        {
            _trialReason = _hxLease.FailureReason; Logger.LogWarning("Hx trial stopped: " + _trialReason); RestoreHx(); return;
        }
        if (_hxLease != null && (toggle || _hxCamera == null || UpscalingGameCameraSelection.UnsupportedReason(_hxCamera, out _).Length != 0))
        {
            RestoreHx();
            return;
        }
        if (!toggle) return;
        var camera = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
        string reason = UpscalingGameCameraSelection.UnsupportedReason(camera, out var role);
        if (reason.Length != 0) { _trialReason = reason; Logger.LogWarning("Hx trial unavailable: " + reason); return; }
        try
        {
            Component? hx = null;
            foreach (var component in camera.GetComponents<MonoBehaviour>())
                if (component != null && component.isActiveAndEnabled && component.GetType().FullName == "HxVolumetricCamera") hx = component;
            if (hx == null) throw new NotSupportedException("Active Hx camera missing.");
            Component? layer = null;
            foreach (var component in camera.GetComponents<MonoBehaviour>())
                if (component != null && component.isActiveAndEnabled && component.GetType().FullName == "UnityEngine.Rendering.PostProcessing.PostProcessLayer") layer = component;
            _hxLease = new HxPostProcessingTrial(hx, layer!); _hxCamera = camera;
            _trialReason = "";
            Logger.LogInfo($"Hx post-transparency trial ON: camera={camera.GetInstanceID()}, role={role}. Same Hx material, before post-processing, original late composite bypassed once. F9/camera changes restore vanilla. Gameplay FSR/resolution unchanged.");
        }
        catch (Exception exception) { _trialReason = exception.Message; Logger.LogError("Hx trial unavailable: " + exception); }
    }
    private void RestoreHx()
    {
        if (_hxLease == null) return;
        int completed = _hxLease.CompletedFrames;
        try { _hxLease?.Dispose(); }
        finally { _hxLease = null; _hxCamera = null; }
        Logger.LogInfo($"Hx post-transparency trial OFF: {completed} completed handoffs; original callback restored. Hx render-order/material/AA settings were not modified.");
    }
    private void OnDisable() { RestoreHx(); _gameplay?.BeginShutdown(); }
    private void OnDestroy() { RestoreHx(); _gameplay?.BeginShutdown(); }
    private IEnumerator Start()
    {
        if (!Config.Bind("Diagnostic", "Enabled", false,
            "Startup FSR GPU/lifecycle batch; test-only readbacks can hitch. F9 is the Hx-only trial. F10 explicitly enables experimental gameplay FSR, F11 cycles quality. FSR defaults Off.").Value) yield break;
        _enabled = true;
        Logger.LogInfo("F9 is the Hx-only comparison. After startup checks pass, F10 requests experimental gameplay FSR and F11 cycles quality. Remove GateA.CameraProbe first: competing image-method patches are refused. Gameplay FSR defaults Off; unsupported UI/effect layouts remain vanilla.");
        yield return new WaitForSecondsRealtime(10);
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
        {
            Logger.LogWarning("FSR shipped gate unavailable: DX11 required. No graphics API switching.");
            _batch = "GPU batch unavailable: Direct3D11 required";
            yield break;
        }
        try
        {
            string directory = Path.GetDirectoryName(Info.Location)!;
            string path = Path.Combine(directory, "ZeepCentraal.Optikist.upscaling");
            var shaders = new Fsr31ShaderBundle(path, File.ReadAllText(path + ".sha256").Trim());
            _failedBundle = shaders;
            {
                Logger.LogInfo("FSR bundle hash/kernels verified; beginning six-context GPU batch.");
                _batch = "Startup GPU batch running (diagnostic hitches expected)";
                UpscalingRegistryChecks.Run();
                FsrPreparationChecks.Run(shaders.Preparation);
                FsrRenderSessionChecks.Run(shaders.Shaders, shaders.Preparation);
                FsrSessionOwnerChecks.Run(shaders.Shaders, shaders.Preparation);
                foreach (float ratio in new[] { 1.5f, 1.7f, 2f })
                {
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio);
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio, 256, 160);
                }
            }
            shaders.Dispose(); _failedBundle = null;
            _batch = "Startup GPU batch PASSED: reconstruction + lifecycle";
            _gpuPassed = true;
            Logger.LogInfo("Shipped FSR 3.1 reconstruction/lifecycle PASSED: DX11, 3 qualities, 72 reconstruction + 216 owner stress dispatches, preparation, reset/cancellation/retirement/registry checks. Gameplay takeover NOT tested.");
        }
        catch (Exception exception)
        {
            _batch = "Startup GPU batch FAILED — see Player.log; restart game";
            Logger.LogError("Shipped FSR reconstruction FAILED; gameplay unchanged. " + exception);
            if (_failedBundle != null) Logger.LogWarning("FSR diagnostic shader bundle retained until exit; failed checks do not prove GPU retirement completed.");
        }
    }
}
