using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrConfigService : IDisposable
{
    private const string Section = "DXR Reflections Spike";

    private readonly List<Action> _unsubscribeActions = new List<Action>();
    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<float> _renderScale;
    private readonly ConfigEntry<float> _maxRayDistance;
    private readonly ConfigEntry<float> _smoothnessThreshold;
    private readonly ConfigEntry<float> _geometryRadius;
    private readonly ConfigEntry<float> _geometryRecenterDistance;
    private readonly ConfigEntry<int> _maxTracedTriangles;
    private readonly ConfigEntry<bool> _replaceRealtimeProbe;
    private readonly ConfigEntry<string> _debugView;
    private readonly ConfigEntry<bool> _diagnosticLogging;

    public DxrConfigService(ConfigFile config, Plugin plugin)
    {
        _enabled = Bind(config, "1. Enabled", false,
            "Experimental Windows DX12 hardware-raytraced reflections. Requires -force-d3d12 and a DXR-capable GPU.");
        _renderScale = Bind(config, "2. Render Scale", 0.5f,
            new ConfigDescription("DXR texture scale relative to active camera.", new AcceptableValueList<float>(0.25f, 0.5f, 1f)));
        _maxRayDistance = Bind(config, "3. Max Ray Distance", 64f,
            Range("Maximum reflection ray distance in metres.", 8f, 256f));
        _smoothnessThreshold = Bind(config, "4. Smoothness Threshold", 0.8f,
            Range("Minimum deferred smoothness receiving DXR reflections.", 0.5f, 1f));
        _geometryRadius = Bind(config, "5. Geometry Radius", 128f,
            Range("Static geometry radius around active camera.", 32f, 512f));
        _geometryRecenterDistance = Bind(config, "6. Geometry Recenter Distance", 32f,
            Range("Camera movement before rebuilding traced geometry.", 8f, 128f));
        _maxTracedTriangles = Bind(config, "7. Max Traced Triangles", 2_000_000,
            Range("Maximum triangles added to acceleration structure.", 100_000, 10_000_000));
        _replaceRealtimeProbe = Bind(config, "8. Replace Realtime Probe", true,
            "Suspend game's realtime cubemap probe only while DXR output is ready.");
        _debugView = Bind(config, "9. Debug View", DxrDebugView.Composite.ToString(),
            new ConfigDescription(
                "Composite normal output, show DXR only, or visualize hit/miss pixels.",
                new AcceptableValueList<string>("Composite", "DXR Only", "Hit Mask")));
        _diagnosticLogging = Bind(config, "10. Diagnostic Logging", true,
            "Log capability, acceleration-structure, geometry, and render-target diagnostics.");

        RefreshOptions();
        SettingsApi.ConfigureModSettingsTabs(plugin, builder => builder.Tab("DXR", Section));
    }

    public DxrOptions Options { get; } = new DxrOptions();
    public event Action? Changed;

    public void Dispose()
    {
        foreach (Action unsubscribe in _unsubscribeActions)
            unsubscribe();
    }

    private ConfigEntry<T> Bind<T>(ConfigFile config, string key, T defaultValue, string description)
        => Bind(config, key, defaultValue, new ConfigDescription(description));

    private ConfigEntry<T> Bind<T>(ConfigFile config, string key, T defaultValue, ConfigDescription description)
    {
        ConfigEntry<T> entry = config.Bind(Section, key, defaultValue, description);
        entry.SettingChanged += OnSettingChanged;
        _unsubscribeActions.Add(() => entry.SettingChanged -= OnSettingChanged);
        return entry;
    }

    private static ConfigDescription Range<T>(string description, T minimum, T maximum)
        where T : IComparable
        => new ConfigDescription(description, new AcceptableValueRange<T>(minimum, maximum));

    private void OnSettingChanged(object sender, EventArgs args)
    {
        RefreshOptions();
        Changed?.Invoke();
    }

    private void RefreshOptions()
    {
        Options.Enabled = _enabled.Value;
        Options.RenderScale = _renderScale.Value;
        Options.MaxRayDistance = _maxRayDistance.Value;
        Options.SmoothnessThreshold = _smoothnessThreshold.Value;
        Options.GeometryRadius = _geometryRadius.Value;
        Options.GeometryRecenterDistance = _geometryRecenterDistance.Value;
        Options.MaxTracedTriangles = _maxTracedTriangles.Value;
        Options.ReplaceRealtimeProbe = _replaceRealtimeProbe.Value;
        Options.DebugView = DxrOptions.TryParseDebugView(_debugView.Value, out DxrDebugView view)
            ? view
            : DxrDebugView.Composite;
        Options.DiagnosticLogging = _diagnosticLogging.Value;
        Options.Normalize();
    }
}
