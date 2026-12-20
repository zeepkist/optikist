using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class InterfacePatches
{
    private sealed class Indicator
    {
        public int Mode;
        public string? Language, Text;
    }

    private static readonly ConditionalWeakTable<DrawPlayersIndicator, Indicator> Indicators = new();
    private static readonly ConditionalWeakTable<LEV_SliderHandleSize, Vector3[]> Corners = new();

    public static bool IndicatorPrefix(DrawPlayersIndicator __instance, TextMeshProUGUI ___theText,
        BoolReference ___DrawOtherPlayers, BoolReference ___DrawOtherPlayersNames, BoolReference ___ChatEnabled,
        out bool __state)
    {
        __state = false;
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.CachePlayerHints || ___theText == null)
            return true;

        // V18 substitutes literal V, B and G. Let the game format the hint whenever its inputs change.
        int mode = !ZeepkistClient.ZeepkistNetwork.IsConnected ? 0 :
            !___DrawOtherPlayers.Value ? 1 : !___DrawOtherPlayersNames.Value ? 2 : !___ChatEnabled.Value ? 3 : 0;
        var entry = Indicators.GetOrCreateValue(__instance);
        string language = mode == 0 ? string.Empty : I2.Loc.LocalizationManager.CurrentLanguage;
        if (entry.Text != null && entry.Mode == mode && entry.Language == language && entry.Text == ___theText.text)
            return false;

        entry.Mode = mode;
        entry.Language = language;
        entry.Text = null;
        __state = true;
        return true;
    }

    public static void IndicatorPostfix(DrawPlayersIndicator __instance, TextMeshProUGUI ___theText, bool __state)
    {
        if (__state && ___theText != null) Indicators.GetOrCreateValue(__instance).Text = ___theText.text;
    }

    public static bool SliderPrefix(LEV_SliderHandleSize __instance, RectTransform ___sliderKnob)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.ReuseSliderCorners || ___sliderKnob == null)
            return true;
        var corners = Corners.GetValue(__instance, static _ => new Vector3[4]);
        ___sliderKnob.GetWorldCorners(corners);
        float min = corners[0].y, max = min;
        for (int i = 1; i < corners.Length; i++)
        {
            float y = corners[i].y;
            if (y < min) min = y;
            if (y > max) max = y;
        }
        ___sliderKnob.sizeDelta = new Vector2(max - min, 0f);
        return false;
    }
}
