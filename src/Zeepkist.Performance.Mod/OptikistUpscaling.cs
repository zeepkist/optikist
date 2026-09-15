using System;
using System.IO;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

/// <summary>Optikist-owned DX11 host. No Raykist reference or native DLL loading.</summary>
internal sealed class OptikistUpscaling : MonoBehaviour
{
    private UpscalingRuntimeHost? _host;
    private ConfigEntry<Upscaler>? _backend;
    private ConfigEntry<UpscalingQuality>? _quality;
    private Action<string>? _log;
    private Func<bool>? _ownerEnabled;
    private string _previous = "";
    private bool _stopping;
    // Retain pending owners if Unity stops pumping updates during process exit.
    private static readonly System.Collections.Generic.List<UpscalingRuntimeHost> Retained = new();
    public string Status => SystemInfo.graphicsDeviceType + ": " + (_host?.Status ?? "Upscaling Off");
    public void Initialize(ConfigEntry<Upscaler> backend, ConfigEntry<UpscalingQuality> quality, string directory, Action<string> log, Func<bool> ownerEnabled)
    {
        _backend = backend; _quality = quality; _log = log; _ownerEnabled = ownerEnabled;
        _host = new UpscalingRuntimeHost(() => {
            string bundle = Path.GetFullPath(Path.Combine(directory, "ZeepCentraal.Optikist.upscaling"));
            string hash = File.ReadAllText(bundle + ".sha256").Trim();
            return new Fsr31GameplayRuntime(bundle, hash);
        });
    }
    private void Update()
    {
        if (_host == null || _backend == null || _quality == null) return;
        if (_stopping)
        {
            _host.Tick(Upscaler.Off, _quality.Value, "");
            if (_host.ShutdownComplete) Destroy(gameObject);
            return;
        }
        string reason = !PerformanceRuntime.Active || _ownerEnabled?.Invoke() != true ? "Optikist disabled; vanilla active" :
            Chainloader.PluginInfos.ContainsKey("zeepcentraal.gatea.fsrprobe") ? "GateA.FsrProbe installed; Optikist FSR deferred to diagnostic owner" :
            Chainloader.PluginInfos.ContainsKey("zeepcentraal.gatea.cameraprobe") ? "GateA.CameraProbe installed; remove camera diagnostic before enabling Optikist FSR" :
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ? "DX12 upscaling requires a Raykist backend; Optikist does not initialize DX12" :
            _backend.Value != Upscaler.Fsr31 && _backend.Value != Upscaler.Off ? "Requested vendor backend is not available; vanilla active" : "";
        _host.Tick(_backend.Value, _quality.Value, reason);
        if (_previous != Status) { _previous = Status; _log?.Invoke("Upscaling: " + Status); }
    }
    public void Stop()
    {
        if (_stopping) return;
        _stopping = true; _host?.BeginShutdown();
    }
    private void OnDisable() => Stop();
    private void OnDestroy()
    {
        Stop();
        if (_host != null && !_host.ShutdownComplete) Retained.Add(_host);
    }
}
