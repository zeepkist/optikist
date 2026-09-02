namespace ZeepCentraal.ZeepkistPerformance;

public readonly struct LightStateInputs
{
    public LightStateInputs(
        bool categoryEnabled,
        bool onlinePlayerAllowed,
        bool withinDistance,
        bool logicEnabled,
        bool globalVolumetrics,
        bool categoryVolumetrics,
        bool blockAllowsVolumetrics,
        bool globalShadows,
        bool globalVolumetricShadows,
        bool categoryVolumetricShadows,
        bool unityShadows,
        bool directBudgetAllowed = true,
        bool volumetricBudgetAllowed = true,
        bool shadowBudgetAllowed = true)
    {
        CategoryEnabled = categoryEnabled;
        OnlinePlayerAllowed = onlinePlayerAllowed;
        WithinDistance = withinDistance;
        LogicEnabled = logicEnabled;
        GlobalVolumetrics = globalVolumetrics;
        CategoryVolumetrics = categoryVolumetrics;
        BlockAllowsVolumetrics = blockAllowsVolumetrics;
        GlobalShadows = globalShadows;
        GlobalVolumetricShadows = globalVolumetricShadows;
        CategoryVolumetricShadows = categoryVolumetricShadows;
        UnityShadows = unityShadows;
        DirectBudgetAllowed = directBudgetAllowed;
        VolumetricBudgetAllowed = volumetricBudgetAllowed;
        ShadowBudgetAllowed = shadowBudgetAllowed;
    }

    public bool CategoryEnabled { get; }
    public bool OnlinePlayerAllowed { get; }
    public bool WithinDistance { get; }
    public bool LogicEnabled { get; }
    public bool GlobalVolumetrics { get; }
    public bool CategoryVolumetrics { get; }
    public bool BlockAllowsVolumetrics { get; }
    public bool GlobalShadows { get; }
    public bool GlobalVolumetricShadows { get; }
    public bool CategoryVolumetricShadows { get; }
    public bool UnityShadows { get; }
    public bool DirectBudgetAllowed { get; }
    public bool VolumetricBudgetAllowed { get; }
    public bool ShadowBudgetAllowed { get; }
}

public readonly struct EffectiveLightState
{
    public EffectiveLightState(
        bool unityEnabled,
        bool unityShadows,
        bool volumetricEnabled,
        bool volumetricShadows)
    {
        UnityEnabled = unityEnabled;
        UnityShadows = unityShadows;
        VolumetricEnabled = volumetricEnabled;
        VolumetricShadows = volumetricShadows;
    }

    public bool UnityEnabled { get; }
    public bool UnityShadows { get; }
    public bool VolumetricEnabled { get; }
    public bool VolumetricShadows { get; }
}

public static class LightStateEvaluator
{
    public static EffectiveLightState Evaluate(in LightStateInputs input)
    {
        bool unity = input.CategoryEnabled &&
                     input.OnlinePlayerAllowed &&
                     input.WithinDistance &&
                     input.LogicEnabled &&
                     input.DirectBudgetAllowed;
        bool unityShadows = unity &&
                            input.GlobalShadows &&
                            input.UnityShadows &&
                            input.ShadowBudgetAllowed;
        bool volumetric = unity &&
                          input.GlobalVolumetrics &&
                          input.CategoryVolumetrics &&
                          input.BlockAllowsVolumetrics &&
                          input.VolumetricBudgetAllowed;
        bool volumetricShadows = volumetric &&
                                 input.GlobalVolumetricShadows &&
                                 input.CategoryVolumetricShadows &&
                                 unityShadows;
        return new EffectiveLightState(unity, unityShadows, volumetric, volumetricShadows);
    }
}
