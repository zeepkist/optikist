namespace ZeepCentraal.Optikist;

public static class CustomLightBudgetApi
{
    // Main Unity thread only. Notify after companion mods change static light geometry or properties.
    public static void Invalidate(LightLOD light) => CustomLightBudgetRuntime.Notify(light);
}
