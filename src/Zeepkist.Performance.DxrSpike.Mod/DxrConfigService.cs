using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrConfigService : IDisposable
{
    private const string ReflectionsSection = "DXR Reflections Spike";
    private const string ShadowsSection = "DXR Shadows";
    private const string VolumetricsSection = "DXR Volumetrics";

    private readonly List<Action> _unsubscribeActions = new List<Action>();
    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<bool> _enableReflections;
    private readonly ConfigEntry<bool> _includeRacerGeometry;
    private readonly ConfigEntry<bool> _includeDynamicObjects;
    private readonly ConfigEntry<int> _maxReflectedRemoteRacers;
    private readonly ConfigEntry<int> _maxDynamicRenderers;
    private readonly ConfigEntry<int> _maxDynamicTriangles;
    private readonly ConfigEntry<float> _renderScale;
    private readonly ConfigEntry<float> _maxRayDistance;
    private readonly ConfigEntry<float> _smoothnessThreshold;
    private readonly ConfigEntry<float> _geometryRadius;
    private readonly ConfigEntry<float> _geometryRecenterDistance;
    private readonly ConfigEntry<int> _maxTracedTriangles;
    private readonly ConfigEntry<bool> _replaceRealtimeProbe;
    private readonly ConfigEntry<string> _debugView;
    private readonly ConfigEntry<bool> _diagnosticLogging;
    private readonly ConfigEntry<bool> _enableDxrSunShadows;
    private readonly ConfigEntry<bool> _enableDxrLocalShadows;
    private readonly ConfigEntry<float> _shadowRenderScale;
    private readonly ConfigEntry<int> _maxLocalShadowLights;
    private readonly ConfigEntry<bool> _enableDxrVolumetricLighting;
    private readonly ConfigEntry<float> _volumetricRenderScale;
    private readonly ConfigEntry<int> _maxVolumetricLocalLights;
    private bool _settingsUiRegistered;

    public DxrConfigService(ConfigFile config)
    {
        _enabled = Bind(config, ReflectionsSection, "1. Enabled", false,
            "Master switch for experimental Windows DX12 hardware ray tracing. Requires -force-d3d12 and a DXR-capable GPU.");
        _renderScale = Bind(config, ReflectionsSection, "2. Render Scale", 0.5f,
            new ConfigDescription("DXR texture scale relative to active camera.", new AcceptableValueList<float>(0.25f, 0.5f, 1f)));
        _maxRayDistance = Bind(config, ReflectionsSection, "3. Max Ray Distance", 64f,
            Range("Maximum reflection ray distance in metres.", 8f, 256f));
        _smoothnessThreshold = Bind(config, ReflectionsSection, "4. Smoothness Threshold", 0.8f,
            Range("Minimum deferred smoothness receiving DXR reflections.", 0.5f, 1f));
        _geometryRadius = Bind(config, ReflectionsSection, "5. Geometry Radius", 128f,
            Range("Traced geometry radius around active camera.", 32f, 512f));
        _geometryRecenterDistance = Bind(config, ReflectionsSection, "6. Geometry Recenter Distance", 32f,
            Range("Camera movement before rebuilding traced geometry.", 8f, 128f));
        _maxTracedTriangles = Bind(config, ReflectionsSection, "7. Max Traced Triangles", 2_000_000,
            Range("Maximum static triangles added to acceleration structure.", 100_000, 10_000_000));
        _replaceRealtimeProbe = Bind(config, ReflectionsSection, "8. Replace Realtime Probe", true,
            "[hidden] Legacy key retained for compatibility. DXR always replaces all game reflection probes.");
        _debugView = Bind(config, ReflectionsSection, "9. Debug View", DxrDebugView.Composite.ToString(),
            new ConfigDescription(
                "Composite output or inspect individual DXR buffers.",
                new AcceptableValueList<string>(
                    "Composite", "DXR Only", "Hit Mask", "Shadow Visibility", "Volumetrics", "Dynamic Geometry",
                    "Volumetric Density", "Volumetric Scattering", "Volumetric Transmittance",
                    "Volumetric Light Selection", "Godray Visibility", "HX Fallback Reason")));
        _diagnosticLogging = Bind(config, ReflectionsSection, "10. Diagnostic Logging", true,
            "Log capability, acceleration-structure, geometry, and render-target diagnostics.");
        _enableReflections = Bind(config, ReflectionsSection, "11. Enable Reflections", true,
            "Render hardware-raytraced reflections while master switch is enabled.");
        _includeRacerGeometry = Bind(config, ReflectionsSection, "12. Include Racer Geometry", true,
            "Include local or spectated racer and a capped set of remote racers.");
        _includeDynamicObjects = Bind(config, ReflectionsSection, "13. Include Dynamic Objects", true,
            "Include nearby rigidbody, animated, and skinned geometry.");
        _maxReflectedRemoteRacers = Bind(config, ReflectionsSection, "14. Max Reflected Remote Racers", 8,
            Range("Maximum additional remote racers in the acceleration structure. Zero disables them.", 0, 63));
        _maxDynamicRenderers = Bind(config, ReflectionsSection, "15. Max Dynamic Renderers", 512,
            Range("Maximum non-racer dynamic renderers. Zero disables them.", 0, 4096));
        _maxDynamicTriangles = Bind(config, ReflectionsSection, "16. Max Dynamic Triangles", 1_000_000,
            Range("Maximum non-racer dynamic triangles. Zero disables them.", 0, 10_000_000));

        _enableDxrSunShadows = Bind(config, ShadowsSection, "1. Enable DXR Sun Shadows", false,
            "Replace the selected directional sun raster shadow map with DXR visibility.");
        _enableDxrLocalShadows = Bind(config, ShadowsSection, "2. Enable DXR Local Shadows", false,
            "Replace shadows for a capped set of active point and spot lights.");
        _shadowRenderScale = Bind(config, ShadowsSection, "3. Shadow Render Scale", 0.5f,
            new ConfigDescription("DXR shadow texture scale relative to active camera.", new AcceptableValueList<float>(0.25f, 0.5f, 1f)));
        _maxLocalShadowLights = Bind(config, ShadowsSection, "4. Max Local Shadow Lights", 4,
            Range("Maximum point and spot lights receiving DXR shadows. Zero disables local DXR shadows.", 0, 16));

        _enableDxrVolumetricLighting = Bind(config, VolumetricsSection, "1. Enable DXR Volumetric Lighting", false,
            "Completely replace supported Hx rendering with custom DXR atmospheric lighting. Unsupported Hx features atomically fall back to Hx.");
        _volumetricRenderScale = Bind(config, VolumetricsSection, "2. Volumetric Render Scale", 0.5f,
            new ConfigDescription("DXR volumetric texture scale relative to active camera.", new AcceptableValueList<float>(0.25f, 0.5f, 1f)));
        _maxVolumetricLocalLights = Bind(config, VolumetricsSection, "3. Max Volumetric Local Lights", 8,
            Range("Maximum Hx point and spot lights considered by DXR volumetrics. Zero keeps directional atmosphere only.", 0, 32));

        RefreshOptions();
    }

    public void RegisterSettingsUi(Plugin plugin)
    {
        if (_settingsUiRegistered)
            return;

        SettingsApi.ConfigureModSettingsTabs(plugin, builder =>
        {
            builder.Tab("Reflections", ReflectionsSection);
            builder.Tab("Shadows", ShadowsSection);
            builder.Tab("Volumetrics", VolumetricsSection);
        });
        _settingsUiRegistered = true;
    }

    public void ClearSettingsUi()
    {
        SettingsApi.ClearModSettingsTabs(Plugin.PluginGuid);
        _settingsUiRegistered = false;
    }

    public DxrOptions Options { get; } = new DxrOptions();
    public event Action? Changed;

    public void Dispose()
    {
        foreach (Action unsubscribe in _unsubscribeActions)
            unsubscribe();
    }

    private ConfigEntry<T> Bind<T>(ConfigFile config, string section, string key, T defaultValue, string description)
        => Bind(config, section, key, defaultValue, new ConfigDescription(description));

    private ConfigEntry<T> Bind<T>(ConfigFile config, string section, string key, T defaultValue, ConfigDescription description)
    {
        ConfigEntry<T> entry = config.Bind(section, key, defaultValue, description);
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
        Options.EnableReflections = _enableReflections.Value;
        Options.IncludeRacerGeometry = _includeRacerGeometry.Value;
        Options.IncludeDynamicObjects = _includeDynamicObjects.Value;
        Options.MaxReflectedRemoteRacers = _maxReflectedRemoteRacers.Value;
        Options.MaxDynamicRenderers = _maxDynamicRenderers.Value;
        Options.MaxDynamicTriangles = _maxDynamicTriangles.Value;
        Options.EnableDxrSunShadows = _enableDxrSunShadows.Value;
        Options.EnableDxrLocalShadows = _enableDxrLocalShadows.Value;
        Options.ShadowRenderScale = _shadowRenderScale.Value;
        Options.MaxLocalShadowLights = _maxLocalShadowLights.Value;
        Options.EnableDxrVolumetricLighting = _enableDxrVolumetricLighting.Value;
        Options.VolumetricRenderScale = _volumetricRenderScale.Value;
        Options.MaxVolumetricLocalLights = _maxVolumetricLocalLights.Value;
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
