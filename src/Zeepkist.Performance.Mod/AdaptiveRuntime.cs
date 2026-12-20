using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class AdaptiveRuntime
{
    internal static readonly AdaptiveQuality Quality = new();
    private static readonly FrameTiming[] Timings = new FrameTiming[1];
    private static int _captureFrame = -1;
    private static int _scene = int.MinValue;
    private static bool _gameplay;

    internal static void CaptureTimings()
    {
        int frame = Time.frameCount;
        if (_captureFrame == frame) return;
        FrameTimingManager.CaptureFrameTimings();
        _captureFrame = frame;
    }

    internal static void Tick()
    {
        var options = PerformanceRuntime.Options;
        if (options.AdaptivePreset == QualityPreset.Manual || !FeatureAvailability.Available(Feature.Adaptive)) return;
        int previous = Quality.Level;
        try { Observe(options); }
        catch (Exception error)
        {
            Quality.Reset();
            FeatureAvailability.Disable(Feature.Adaptive, error, PerformanceRuntime.Logger.LogWarning);
        }
        if (Quality.Level != previous && FeatureAvailability.Available(Feature.LightLimits))
            CustomLightBudgetRuntime.InvalidateSelection();
    }

    private static void Observe(PerformanceOptions options)
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.handle != _scene)
        {
            _scene = scene.handle;
            _gameplay = scene.name == "GameScene";
            Quality.Reset();
        }
        var player = PlayerManager.Instance;
        var master = player == null ? null : player.currentMaster;
        if (!_gameplay || !Application.isFocused || Time.timeScale <= 0 || master == null ||
            !master.everythingLoaded || master.isPhotoMode ||
            (master.pauseMenuHandler != null && master.pauseMenuHandler.IsPaused))
        {
            Quality.Reset();
            return;
        }

        CaptureTimings();
        FrameTiming timing = FrameTimingManager.GetLatestTimings(1, Timings) == 0 ? default : Timings[0];
        Quality.Observe(options.AdaptivePreset, options.AdaptiveTargetFps, Time.realtimeSinceStartup,
            timing.cpuTimePresentCalled, timing.gpuFrameTime, Time.unscaledDeltaTime * 1000.0);
    }
}
