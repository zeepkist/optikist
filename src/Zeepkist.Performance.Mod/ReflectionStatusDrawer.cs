using Imui.Controls;
using Imui.Core;
using ZeepSDK.Settings.Drawers;

namespace ZeepCentraal.Optikist;

internal sealed class ReflectionStatusDrawer : IZeepSettingsDrawer
{
    public void Draw(ImGui gui, ZeepSettingsDrawContext context)
    {
        gui.Text("Screen reflections: " + HybridReflectionRuntime.Status, new ImTextSettings(18));
        gui.Text("Camera: " + HybridReflectionRuntime.CameraPath + "; SSR renderer calls: " + HybridReflectionRuntime.Invocations,
            new ImTextSettings(18));
        gui.Text("Planar mirrors: " + PlanarReflectionRuntime.Status, new ImTextSettings(18));
        gui.Text("Eligible surfaces: " + PlanarReflectionRuntime.EligibleSurfaces + "; selected: " + PlanarReflectionRuntime.SelectedName +
            "; captures: " + PlanarReflectionRuntime.Captures, new ImTextSettings(18));
    }
}
