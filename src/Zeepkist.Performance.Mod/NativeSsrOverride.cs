using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace ZeepCentraal.Optikist;

// Native preset selection also writes iterations, thickness and resolution during Render.
internal class NativeSsrOverride
{
    private ScreenSpaceReflections? _settings;
    private Camera? _camera;
    private bool _enabled, _applied;
    private ScreenSpaceReflectionPreset _preset;
    private float _distance, _thickness;
    private int _iterations;
    private ScreenSpaceReflectionResolution _resolution;
    private DepthTextureMode _addedFlags;

    public void Apply(ScreenSpaceReflections settings, Camera camera)
    {
        Restore();
        _settings = settings; _camera = camera; _enabled = settings.enabled.value;
        _preset = settings.preset.value; _distance = settings.maximumMarchDistance.value;
        _iterations = settings.maximumIterationCount.value; _thickness = settings.thickness.value;
        _resolution = settings.resolution.value;
        _addedFlags = (DepthTextureMode.Depth | DepthTextureMode.MotionVectors) & ~camera.depthTextureMode;
        _applied = true;
        camera.depthTextureMode |= _addedFlags;
        settings.enabled.value = true;
        settings.preset.value = ScreenSpaceReflectionPreset.Medium;
        settings.maximumMarchDistance.value = 80;
    }

    public void Restore()
    {
        if (!_applied) return;
        if (_settings != null)
        {
            _settings.enabled.value = _enabled; _settings.preset.value = _preset;
            _settings.maximumMarchDistance.value = _distance;
            _settings.maximumIterationCount.value = _iterations;
            _settings.thickness.value = _thickness; _settings.resolution.value = _resolution;
        }
        if (_camera != null) _camera.depthTextureMode &= ~_addedFlags;
        _settings = null; _camera = null; _applied = false;
    }
}
