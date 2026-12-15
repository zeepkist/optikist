using System;

namespace ZeepCentraal.Optikist;

internal static class SkipIntroPatch
{
    public static bool Prefix(PressAnyKeyToStartGame __instance)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.SkipIntro)
            return true;

        var advance = PatchContractRuntime.Method(typeof(PressAnyKeyToStartGame), "LoadNextLevel", Type.EmptyTypes);
        if (advance == null)
            return true;

        // Preserve Start's panel cleanup, then use the game's normal button-press path.
        __instance.disableThisIntroPanel.SetActive(false);
        advance.Invoke(__instance, null);
        return false;
    }
}
