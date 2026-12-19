using BepInEx.Configuration;
using Imui.Controls;
using Imui.Core;
using Imui.Rendering;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.UI;

namespace ZeepCentraal.Optikist;

internal static class CompatibilityDrawer
{
    public static bool DrawUnavailable(ImGui gui, Feature feature, string label)
    {
        if (!PerformanceRuntime.Options.Enabled || FeatureAvailability.Available(feature)) return false;
        gui.Text(label + " unavailable for this game version", new ImTextSettings(20));
        gui.TooltipAtLastControl("Optikist could not apply this feature. Your setting is saved. See the BepInEx log for details.");
        return true;
    }
}

// Keeps numeric config keys compatible while presenting named quality presets.
internal sealed class PerformancePresetDrawer<T> : IZeepSettingsDrawer
{
    private readonly ConfigEntry<T> _entry;
    private readonly Feature _feature;
    private readonly string _label;
    private readonly T[] _values;
    private readonly string[] _choices;
    private string _selected;

    public PerformancePresetDrawer(ConfigEntry<T> entry, string label, T[] values, string[] names, Feature feature)
    {
        _feature = feature;
        _entry = entry;
        _label = label;
        _values = values;
        _choices = new string[values.Length];
        for (int i = 0; i < values.Length; i++)
            _choices[i] = PerformanceSettingPresets.Label(values[i], values, names);
        _selected = PerformanceSettingPresets.Label(entry.Value, values, names);
    }

    public void Draw(ImGui gui, ZeepSettingsDrawContext context)
    {
        if (CompatibilityDrawer.DrawUnavailable(gui, _feature, _label)) return;
        // Config may also be changed outside this drawer. Keep its displayed value current.
        int selectedIndex = System.Array.IndexOf(_values, _entry.Value);
        _selected = selectedIndex >= 0 ? _choices[selectedIndex] : "Custom (" + _entry.Value + ")";
        gui.BeginHorizontal(gui.GetLayoutWidth());
        float width = gui.GetLayoutWidth();
        float height = gui.GetRowHeight();
        float spacing = gui.Style.Layout.Spacing;
        var textRect = gui.Layout.GetRect(width / 3 - spacing, height);
        gui.Text(_label, textRect, false, ImTextOverflow.Ellipsis);
        gui.Layout.AddRect(textRect);
        gui.AddSpacing();
        if (gui.BeginDropdown(_selected, new ImSize(width * 2 / 3 - spacing - 100, height)))
        {
            for (int i = 0; i < _values.Length; i++)
            {
                if (!gui.Menu(_choices[i], i == selectedIndex)) continue;
                _entry.Value = _values[i];
                gui.CloseDropdown();
            }
            gui.EndDropdown();
        }
        gui.TooltipAtLastControl(_entry.Description.Description);
        if (gui.Button("Reset", (100, height)))
            _entry.BoxedValue = _entry.DefaultValue;
        gui.EndHorizontal();
    }
}
