using System;
using BepInEx;
using Imui.Controls;
using Imui.Core;
using Imui.Rendering;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Storage;
using ZeepSDK.UI;

namespace ZeepCentraal.ZeepkistPerformance;

internal sealed class PerformanceSettings : IDisposable
{
    private const string StorageName = "performance-settings";
    private readonly IModStorage _storage;

    public PerformanceSettings(BaseUnityPlugin plugin)
    {
        _storage = StorageApi.CreateModStorage(plugin);
        Options = Load();
        Options.Normalize();
    }

    public PerformanceOptions Options { get; }
    public event Action? Changed;

    public IZeepSettingsDrawer CreateDrawer() => new PerformanceSettingsDrawer(this);

    public void NotifyChanged()
    {
        Options.Normalize();
        Changed?.Invoke();
    }

    public void Save()
    {
        Options.Normalize();
        _storage.SaveToJson(StorageName, Options);
    }

    public void Dispose() => Save();

    private PerformanceOptions Load()
    {
        if (!_storage.JsonFileExists(StorageName))
            return new PerformanceOptions();

        return _storage.LoadFromJson<PerformanceOptions>(StorageName) ?? new PerformanceOptions();
    }
}

internal sealed class PerformanceSettingsDrawer : IZeepSettingsDrawer
{
    private const float ResetWidth = 90f;
    private readonly PerformanceSettings _settings;

    public PerformanceSettingsDrawer(PerformanceSettings settings) => _settings = settings;

    public void Draw(ImGui gui, ZeepSettingsDrawContext context)
    {
        PerformanceOptions options = _settings.Options;

        Header(gui, "General");
        Bool(gui, "Enabled", "Enable all performance patches.", () => options.Enabled, value => options.Enabled = value, true);

        Header(gui, "Loading");
        Bool(gui, "Metadata cache", "Cache level-list metadata between launches.", () => options.EnableMetadataCache, value => options.EnableMetadataCache = value, true);
        Bool(gui, "Level-load batching", "Load blocks until frame budget expires.", () => options.EnableLevelLoadBatching, value => options.EnableLevelLoadBatching = value, true);
        Int(gui, "Level-load budget (ms)", "Main-thread block construction budget per loading frame.", () => options.LevelLoadBudgetMs, value => options.LevelLoadBudgetMs = value, 8, 1, 50);
        Bool(gui, "Fast legacy CSV parser", "Use allocation-reduced parser for valid legacy rows.", () => options.EnableFastLegacyCsvParser, value => options.EnableFastLegacyCsvParser = value, true);

        Header(gui, "Online Ghosts");
        Bool(gui, "Interpolation pooling", "Reuse received transform state objects.", () => options.EnableInterpolationPooling, value => options.EnableInterpolationPooling = value, true);
        Bool(gui, "Fade material caching", "Reuse renderer material arrays while ghosts fade.", () => options.EnableFadeMaterialCaching, value => options.EnableFadeMaterialCaching = value, true);
        Bool(gui, "Suspend disabled particles", "Do not retain remote particle pools while vanilla remote particles are disabled.", () => options.EnableDisabledParticleSuspension, value => options.EnableDisabledParticleSuspension = value, true);
        Bool(gui, "Suspend disabled ragdolls", "Make remote ragdoll bodies kinematic while vanilla online physics is disabled.", () => options.EnableDisabledRagdollSuspension, value => options.EnableDisabledRagdollSuspension = value, true);

        Header(gui, "Lighting");
        Bool(gui, "Volumetric state sync", "Apply global, category, light, and shadow state together.", () => options.EnableVolumetricStateSync, value => options.EnableVolumetricStateSync = value, true);
        Bool(gui, "Suspend inactive volumetric lights", "Remove inactive Hx lights from global sets and octrees.", () => options.EnableInactiveVolumetricLightSuspension, value => options.EnableInactiveVolumetricLightSuspension = value, true);
        Bool(gui, "Suspend idle lamp watchers", "Disable scale polling on lamps that do not scale.", () => options.EnableIdleLampWatcherSuspension, value => options.EnableIdleLampWatcherSuspension = value, true);
        Bool(gui, "Logic-light change detection", "Skip unchanged logic-lamp native property writes.", () => options.EnableLogicLightChangeDetection, value => options.EnableLogicLightChangeDetection = value, true);
        Bool(gui, "Custom-light visibility budget", "Limit visible custom point and spot light rendering. Photo mode bypasses this budget.", () => options.EnableCustomLightBudget, value => options.EnableCustomLightBudget = value, true);
        Int(gui, "Max direct custom lights", "Maximum custom Unity lights affecting gameplay and editor cameras. Zero keeps only emissive meshes.", () => options.MaxCustomDirectLights, value => options.MaxCustomDirectLights = value, 48, 0, 256);
        Int(gui, "Max volumetric custom lights", "Maximum selected custom lights registered with Hx volumetric rendering.", () => options.MaxCustomVolumetricLights, value => options.MaxCustomVolumetricLights = value, 12, 0, 128);
        Int(gui, "Custom-light shadow faces", "Shadow-map budget: spot lights cost one face; point lights cost six.", () => options.CustomLightShadowFaceBudget, value => options.CustomLightShadowFaceBudget = value, 12, 0, 384);

        Header(gui, "Reflections");
        Bool(gui, "Reflection state guards", "Skip duplicate position and unfinished render requests.", () => options.EnableReflectionStateGuards, value => options.EnableReflectionStateGuards = value, true);
        Bool(gui, "Owned cubemap cleanup", "Destroy runtime sky cubemaps after owning scene unloads.", () => options.EnableOwnedCubemapCleanup, value => options.EnableOwnedCubemapCleanup = value, true);
        Int(gui, "Reflected sky resolution", "Power of two from 256 to 2048. 2048 preserves vanilla quality.", () => options.ReflectedSkyCubemapResolution, value => options.ReflectedSkyCubemapResolution = value, 2048, 256, 2048);

        Header(gui, "Experimental");
        Bool(gui, "Distant wheel physics LOD", "Throttle only distant remote suspension raycasts.", () => options.EnableDistantWheelPhysicsLod, value => options.EnableDistantWheelPhysicsLod = value, false);
        Float(gui, "Wheel LOD start distance", "Distance where remote suspension raycasts begin throttling.", () => options.WheelPhysicsLodStartDistance, value => options.WheelPhysicsLodStartDistance = value, 40f, 5f, 500f);
        Int(gui, "Distant wheel raycast interval", "Frames between distant suspension raycasts.", () => options.DistantWheelRaycastInterval, value => options.DistantWheelRaycastInterval = value, 4, 2, 16);
        Bool(gui, "Realtime probe throttling", "Switch realtime probe to script-driven updates.", () => options.EnableRealtimeProbeThrottling, value => options.EnableRealtimeProbeThrottling = value, false);
        Int(gui, "Realtime probe updates/sec", "Maximum scripted realtime reflection updates per second.", () => options.RealtimeProbeUpdatesPerSecond, value => options.RealtimeProbeUpdatesPerSecond = value, 10, 1, 60);
        Float(gui, "Probe movement threshold", "Movement that requests an immediate probe render.", () => options.RealtimeProbeMovementThreshold, value => options.RealtimeProbeMovementThreshold = value, 1f, 0.05f, 100f);
        Bool(gui, "Scripted probe time slicing", "Render one cubemap face per frame for scripted probes.", () => options.EnableScriptedProbeTimeSlicing, value => options.EnableScriptedProbeTimeSlicing = value, false);
        Bool(gui, "Deterministic light LOD", "Replace random far-light polling with fixed phases.", () => options.EnableLightLodScheduler, value => options.EnableLightLodScheduler = value, false);
        Int(gui, "Light LOD interval", "Frames between far-light distance checks.", () => options.LightLodIntervalFrames, value => options.LightLodIntervalFrames = value, 4, 2, 16);

        Header(gui, "Diagnostics");
        Bool(gui, "Startup summary", "Log enabled modules and normalized budgets at startup.", () => options.LogStartupSummary, value => options.LogStartupSummary = value, true);
    }

    private static void Header(ImGui gui, string text)
    {
        gui.AddSpacing(8);
        gui.Text(text, new ImTextSettings(30));
        gui.AddSpacing(4);
    }

    private void Bool(ImGui gui, string label, string tooltip, Func<bool> get, Action<bool> set, bool defaultValue)
    {
        Row(gui, label, tooltip, size =>
        {
            bool value = get();
            if (!gui.Checkbox(ref value, string.Empty, size))
                return false;
            set(value);
            return true;
        }, () => set(defaultValue));
    }

    private void Int(ImGui gui, string label, string tooltip, Func<int> get, Action<int> set, int defaultValue, int minimum, int maximum)
    {
        Row(gui, label, tooltip, size =>
        {
            int value = get();
            if (!gui.NumericEdit(ref value, size, min: minimum, max: maximum, flags: ImNumericEditFlag.Slider))
                return false;
            set(value);
            return true;
        }, () => set(defaultValue));
    }

    private void Float(ImGui gui, string label, string tooltip, Func<float> get, Action<float> set, float defaultValue, float minimum, float maximum)
    {
        Row(gui, label, tooltip, size =>
        {
            float value = get();
            if (!gui.NumericEdit(ref value, size, min: minimum, max: maximum, flags: ImNumericEditFlag.Slider))
                return false;
            set(value);
            return true;
        }, () => set(defaultValue));
    }

    private void Row(ImGui gui, string label, string tooltip, Func<ImSize, bool> drawControl, Action reset)
    {
        float width = gui.GetLayoutWidth();
        float height = gui.GetRowHeight();
        float spacing = gui.Style.Layout.Spacing;
        gui.Text(label);
        gui.TooltipAtLastControl(tooltip);
        using (gui.Horizontal(width, height))
        {
            bool changed = drawControl(new ImSize(width - ResetWidth - spacing, height));
            if (gui.Button("Reset", new ImSize(ResetWidth, height)))
            {
                reset();
                changed = true;
            }

            if (changed)
                _settings.NotifyChanged();
        }
    }
}
