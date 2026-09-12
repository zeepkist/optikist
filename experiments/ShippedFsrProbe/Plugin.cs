using System;
using System.Collections;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

[BepInPlugin("zeepcentraal.gatea.fsrprobe", "Gate A FSR reconstruction", "0.2.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private bool _enabled;
    private UpscalingHxOpaqueLease? _hxLease;
    private Camera? _hxCamera;
    private void Update()
    {
        if (!_enabled || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) return;
        bool toggle = Input.GetKeyDown(KeyCode.F9);
        if (_hxLease != null && (toggle || _hxCamera == null || UpscalingGameCameraSelection.UnsupportedReason(_hxCamera, out _).Length != 0))
        {
            RestoreHx();
            return;
        }
        if (!toggle) return;
        var camera = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
        string reason = UpscalingGameCameraSelection.UnsupportedReason(camera, out var role);
        if (reason.Length != 0) { Logger.LogWarning("Hx trial unavailable: " + reason); return; }
        try
        {
            Component? hx = null;
            foreach (var component in camera.GetComponents<MonoBehaviour>())
                if (component != null && component.isActiveAndEnabled && component.GetType().FullName == "HxVolumetricCamera") hx = component;
            if (hx == null) throw new NotSupportedException("Active Hx camera missing.");
            _hxLease = new UpscalingHxOpaqueLease(hx); _hxCamera = camera;
            Logger.LogInfo($"Hx opaque-stage trial ON: camera={camera.GetInstanceID()}, role={role}. F9 restores vanilla; camera changes restore automatically. Volumetric settings and gameplay resolution unchanged.");
        }
        catch (Exception exception) { Logger.LogError("Hx trial unavailable: " + exception); }
    }
    private void RestoreHx()
    {
        if (_hxLease == null) return;
        try { _hxLease?.Dispose(); }
        finally { _hxLease = null; _hxCamera = null; }
        Logger.LogInfo("Hx opaque-stage trial OFF: original order and callback state restored.");
    }
    private void OnDisable() { RestoreHx(); }
    private void OnDestroy() { RestoreHx(); }
    private IEnumerator Start()
    {
        if (!Config.Bind("Diagnostic", "Enabled", false,
            "Startup FSR GPU checks; readbacks can hitch. F9 opts into reversible Hx compositor ordering trial; no resolution changes.").Value) yield break;
        _enabled = true;
        Logger.LogInfo("F9 opts into reversible Hx opaque-stage compositor trial on the active gameplay camera. Default order is unchanged.");
        yield return new WaitForSecondsRealtime(10);
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
        {
            Logger.LogWarning("FSR shipped gate unavailable: DX11 required. No graphics API switching.");
            yield break;
        }
        try
        {
            string directory = Path.GetDirectoryName(Info.Location)!;
            string path = Path.Combine(directory, "ZeepCentraal.Optikist.upscaling");
            using (var shaders = new Fsr31ShaderBundle(path, File.ReadAllText(path + ".sha256").Trim()))
            {
                Logger.LogInfo("FSR bundle hash/kernels verified; beginning six-context GPU batch.");
                FsrPreparationChecks.Run(shaders.Preparation);
                foreach (float ratio in new[] { 1.5f, 1.7f, 2f })
                {
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio);
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio, 256, 160);
                }
            }
            Logger.LogInfo("Shipped FSR 3.1 reconstruction PASSED: DX11, 3 qualities, 2 resolutions, 72 dispatches, 12 resets, HDR/orientation/finite output. Gameplay takeover NOT tested.");
        }
        catch (Exception exception) { Logger.LogError("Shipped FSR reconstruction FAILED; gameplay unchanged. " + exception); }
    }
}
