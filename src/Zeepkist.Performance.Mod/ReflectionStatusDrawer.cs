using Imui.Controls;
using Imui.Core;
using ZeepSDK.Settings.Drawers;

namespace ZeepCentraal.Optikist;

internal sealed class ReflectionStatusDrawer : IZeepSettingsDrawer
{
    public void Draw(ImGui gui, ZeepSettingsDrawContext context)
    {
        gui.Text("SSR requested: " + PerformanceRuntime.Options.EnableScreenSpaceReflections + "; status: " + HybridReflectionRuntime.Status, new ImTextSettings(18));
        gui.Text("Camera: " + HybridReflectionRuntime.CameraPath + "; SSR renderer calls: " + HybridReflectionRuntime.Invocations,
            new ImTextSettings(18));
        gui.Text("Planar requested: " + PerformanceRuntime.Options.EnablePlanarReflections + "; status: " + PlanarReflectionRuntime.Status, new ImTextSettings(18));
        gui.Text("Eligible surfaces: " + PlanarReflectionRuntime.EligibleSurfaces + "; selected: " + PlanarReflectionRuntime.SelectedName +
            "; captures: " + PlanarReflectionRuntime.Captures + "; age ms: " + PlanarReflectionRuntime.CaptureAgeMs.ToString("F1"), new ImTextSettings(18));
    }
}
