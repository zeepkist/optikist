using System;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using ZeepCentraal.Optikist;

// User-triggered diagnostic only. Never freezes the game or changes graphics API.
internal sealed class FsrBenchmark
{
    private readonly Fsr31GameplayRuntime _runtime;
    private readonly Camera _camera;
    private readonly Vector3 _position;
    private readonly Quaternion _rotation;
    private readonly float _fov;
    private readonly int _width, _height, _vsync, _cap;
    private readonly UpscalingBenchmarkSettingsLease _settings;
    private readonly Action<string> _log;
    private readonly FrameTiming[] _timings = new FrameTiming[1];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private UpscalingBenchmarkSamples _samples = new UpscalingBenchmarkSamples();
    private int _step;
    private double _started, _last;
    private ulong _lastTiming;
    private bool _timingAvailable = true;
    public bool Running { get; private set; } = true;
    public string Status { get; private set; } = "";
    public FsrBenchmark(Fsr31GameplayRuntime runtime, Camera camera, Action<string> log)
    {
        _runtime = runtime; _camera = camera; _log = log;
        _position = camera.transform.position; _rotation = camera.transform.rotation; _fov = camera.fieldOfView;
        _width = Screen.width; _height = Screen.height; _vsync = QualitySettings.vSyncCount; _cap = Application.targetFrameRate;
        _settings = new UpscalingBenchmarkSettingsLease(runtime.Requested, runtime.Quality, runtime.SpatialReference,
            (backend, quality, reference) => { runtime.Requested = backend; runtime.Quality = quality; runtime.SpatialReference = reference; });
        _log("FSR benchmark BEGIN: 7 modes, 3s warm-up + 10s measurement each; keep photomode camera fixed. " +
            _width + "x" + _height + ", vsync=" + _vsync + ", frameCap=" + _cap + ", GPU=" + SystemInfo.graphicsDeviceName +
            "; Unity GPU timings may be unavailable in this shipped player. No pixel readbacks during benchmark.");
        try { Apply(); }
        catch { Restore(); throw; }
    }
    private string Label => _step == 0 ? "Vanilla" : ((_step % 2 == 1) ? "Spatial reference " : "FSR ") + (UpscalingQuality)((_step - 1) / 2);
    private void Apply()
    {
        _settings.Apply(_step);
        _runtime.ResetPerformanceWindow();
        _samples = new UpscalingBenchmarkSamples();
        _started = _last = _clock.Elapsed.TotalSeconds;
        Status = "BENCHMARK " + (_step + 1) + "/7: " + Label + " warming up — F6 cancels";
    }
    public void Tick()
    {
        if (!Running) return;
        try
        {
            var selected = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
            if (PlayerManager.Instance?.currentMaster?.isPhotoMode != true || selected != _camera || _camera == null || !_camera.isActiveAndEnabled ||
                Vector3.Distance(_position, _camera.transform.position) > .001f || Quaternion.Angle(_rotation, _camera.transform.rotation) > .01f ||
                Mathf.Abs(_fov - _camera.fieldOfView) > .001f || Screen.width != _width || Screen.height != _height ||
                QualitySettings.vSyncCount != _vsync || Application.targetFrameRate != _cap)
            { Cancel("camera, resolution or frame-limit changed"); return; }
            double now = _clock.Elapsed.TotalSeconds;
            double frameStart = _last; double frameMs = (now - _last) * 1000; _last = now;
            double gpu = 0, cpu = 0;
            if (_timingAvailable)
            {
                try
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) != 0 && _timings[0].cpuTimeFrameComplete != 0 &&
                        _timings[0].cpuTimeFrameComplete > _lastTiming)
                    {
                        _lastTiming = _timings[0].cpuTimeFrameComplete;
                        gpu = _timings[0].gpuFrameTime; cpu = _timings[0].cpuFrameTime;
                    }
                }
                catch (Exception error) { _timingAvailable = false; _log("FSR benchmark hardware timing unavailable: " + error.Message); }
            }
            if (now - _started < 3) return;
            if (_step != 0 && !_runtime.Active) { Cancel("FSR did not stay active: " + _runtime.Status); return; }
            if (frameStart >= _started + 3 && UpscalingBenchmarkSamples.Valid(frameMs)) _samples.Add(frameMs, gpu, cpu);
            Status = "BENCHMARK " + (_step + 1) + "/7: " + Label + " measuring " + Math.Max(0, 13 - (now - _started)).ToString("F0") + "s — F6 cancels";
            if (now - _started < 13) return;
            _log("FSR benchmark RESULT: " + Label + ", frames=" + _samples.Count + ", FPS=" + F(_samples.FramesPerSecond) +
                ", frameMeanMs=" + F(_samples.MeanMilliseconds) + ", p95Ms=" + F(_samples.Percentile(.95)) + ", p99Ms=" + F(_samples.Percentile(.99)) +
                ", GPU=" + Timing(_samples.MeanGpuMilliseconds, _samples.GpuCount) + ", UnityCPU=" + Timing(_samples.MeanCpuMilliseconds, _samples.CpuCount) +
                "; hardware samples can be delayed/subsampled, no per-pass GPU attribution.");
            if (++_step < UpscalingBenchmarkSettingsLease.ModeCount) Apply();
            else { Restore(); Status = "BENCHMARK COMPLETE — results in Player.log; original settings restored"; _log(Status); }
        }
        catch (Exception error) { Cancel(error.Message); }
    }
    private static string F(double value) => value.ToString("F3", CultureInfo.InvariantCulture);
    private string Timing(double value, int count) => count == 0 ? "unavailable" : F(value) + "ms (" + count + "/" + _samples.Count + " samples)";
    private void Restore()
    {
        Running = false;
        _settings.Dispose();
        _runtime.ResetPerformanceWindow();
    }
    public void Cancel(string reason)
    {
        if (!Running) return;
        Restore(); Status = "BENCHMARK CANCELLED: " + reason + "; original settings restored"; _log(Status);
    }
}
