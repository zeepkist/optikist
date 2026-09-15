using System;
using Imui.Controls;
using Imui.Core;
using Imui.Rendering;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.UI;

namespace ZeepCentraal.Optikist;

internal sealed class UpscalingStatusDrawer : IZeepSettingsDrawer
{
    private readonly Func<string> _status;
    public UpscalingStatusDrawer(Func<string> status) { _status = status; }
    public void Draw(ImGui gui, ZeepSettingsDrawContext context)
    {
        var rect = gui.Layout.GetRect(gui.GetLayoutWidth(), gui.GetRowHeight() * 2);
        gui.Text(_status(), rect, false, ImTextOverflow.Ellipsis);
        gui.Layout.AddRect(rect);
        gui.TooltipAtLastControl(_status());
    }
}
