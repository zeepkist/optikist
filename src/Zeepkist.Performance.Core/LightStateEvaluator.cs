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
        bool unityShadows)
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
}

public readonly struct EffectiveLightState
{
    public EffectiveLightState(bool unityEnabled, bool volumetricEnabled, bool volumetricShadows)
    {
        UnityEnabled = unityEnabled;
        VolumetricEnabled = volumetricEnabled;
        VolumetricShadows = volumetricShadows;
    }

    public bool UnityEnabled { get; }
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
                     input.LogicEnabled;
        bool volumetric = unity &&
                          input.GlobalVolumetrics &&
                          input.CategoryVolumetrics &&
                          input.BlockAllowsVolumetrics;
        bool volumetricShadows = volumetric &&
                                 input.GlobalShadows &&
                                 input.GlobalVolumetricShadows &&
                                 input.CategoryVolumetricShadows &&
                                 input.UnityShadows;
        return new EffectiveLightState(unity, volumetric, volumetricShadows);
    }
}
