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
    private const string GlobalIlluminationSection = "RTXGI DDGI";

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
    private readonly ConfigEntry<bool> _enableDxrGlobalIllumination;
    private readonly ConfigEntry<int> _giProbeCountX;
    private readonly ConfigEntry<int> _giProbeCountY;
    private readonly ConfigEntry<int> _giProbeCountZ;
    private readonly ConfigEntry<float> _giProbeSpacing;
    private readonly ConfigEntry<int> _giRaysPerProbe;
    private readonly ConfigEntry<int> _giProbesPerFrame;
    private readonly ConfigEntry<int> _maxGiLocalLights;
    private readonly ConfigEntry<float> _giMaxRayDistance;
    private readonly ConfigEntry<float> _giIntensity;
    private readonly ConfigEntry<float> _giHysteresis;
    private readonly ConfigEntry<float> _giNormalBias;
    private readonly ConfigEntry<float> _giViewBias;
    private readonly ConfigEntry<bool> _replaceAmbientLighting;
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
                    "Volumetric Light Selection", "Godray Visibility", "HX Fallback Reason",
                    "Global Illumination")));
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

        _enableDxrGlobalIllumination = Bind(config, GlobalIlluminationSection, "1. Enable RTXGI DDGI", false,
            "Enable camera-centred hardware-raytraced diffuse global illumination.");
        _giProbeCountX = Bind(config, GlobalIlluminationSection, "2. Probe Count X", 16,
            Range("Probe columns across world X.", 4, 32));
        _giProbeCountY = Bind(config, GlobalIlluminationSection, "3. Probe Count Y", 8,
            Range("Probe layers across world Y.", 2, 16));
        _giProbeCountZ = Bind(config, GlobalIlluminationSection, "4. Probe Count Z", 16,
            Range("Probe rows across world Z.", 4, 32));
        _giProbeSpacing = Bind(config, GlobalIlluminationSection, "5. Probe Spacing", 8f,
            Range("World-space metres between DDGI probes.", 2f, 32f));
        _giRaysPerProbe = Bind(config, GlobalIlluminationSection, "6. Rays Per Probe", 64,
            Range("Primary rays traced for each updated probe.", 16, 256));
        _giProbesPerFrame = Bind(config, GlobalIlluminationSection, "7. Probes Per Frame", 256,
            Range("Maximum contiguous probe updates per frame.", 1, 16_384));
        _maxGiLocalLights = Bind(config, GlobalIlluminationSection, "8. Max Local Lights", 8,
            Range("Maximum point and spot lights evaluated at DDGI ray hits.", 0, 16));
        _giMaxRayDistance = Bind(config, GlobalIlluminationSection, "9. Max Ray Distance", 64f,
            Range("Maximum DDGI probe-ray and sun-visibility distance in metres.", 2f, 256f));
        _giIntensity = Bind(config, GlobalIlluminationSection, "10. Indirect Intensity", 1f,
            Range("Multiplier applied to sampled diffuse indirect lighting.", 0f, 4f));
        _giHysteresis = Bind(config, GlobalIlluminationSection, "11. Hysteresis", 0.97f,
            Range("Previous probe-data weight. Higher values reduce flicker but react slower.", 0f, 0.99f));
        _giNormalBias = Bind(config, GlobalIlluminationSection, "12. Normal Bias", 0.2f,
            Range("Surface-normal sampling offset used to reduce probe visibility leaks.", 0f, 2f));
        _giViewBias = Bind(config, GlobalIlluminationSection, "13. View Bias", 0.1f,
            Range("View-direction sampling offset used to reduce probe visibility leaks.", 0f, 2f));
        _replaceAmbientLighting = Bind(config, GlobalIlluminationSection, "14. Replace Ambient Lighting", true,
            "Suppress Built-in ambient lighting once first DDGI probe sweep completes, avoiding double lighting.");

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
            builder.Tab("Global Illumination", GlobalIlluminationSection);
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
        Options.EnableDxrGlobalIllumination = _enableDxrGlobalIllumination.Value;
        Options.GiProbeCountX = _giProbeCountX.Value;
        Options.GiProbeCountY = _giProbeCountY.Value;
        Options.GiProbeCountZ = _giProbeCountZ.Value;
        Options.GiProbeSpacing = _giProbeSpacing.Value;
        Options.GiRaysPerProbe = _giRaysPerProbe.Value;
        Options.GiProbesPerFrame = _giProbesPerFrame.Value;
        Options.MaxGiLocalLights = _maxGiLocalLights.Value;
        Options.GiMaxRayDistance = _giMaxRayDistance.Value;
        Options.GiIntensity = _giIntensity.Value;
        Options.GiHysteresis = _giHysteresis.Value;
        Options.GiNormalBias = _giNormalBias.Value;
        Options.GiViewBias = _giViewBias.Value;
        Options.ReplaceAmbientLighting = _replaceAmbientLighting.Value;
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
