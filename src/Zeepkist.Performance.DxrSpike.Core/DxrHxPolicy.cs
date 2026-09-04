using System;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public enum DxrHxFallbackReason
{
    None,
    MissingCamera,
    MissingShaders,
    MissingHooks,
    CustomFailure,
    DummyLight,
    ProjectorLight,
    AreaLight,
    DensityVolume,
    ParticleDensity,
    VolumetricParticleSystem,
    Transparency,
    UnsupportedCookie,
    UnknownLightType,
}

public readonly struct DxrHxPreflightInput
{
    public DxrHxPreflightInput(
        bool hasCamera,
        bool shadersReady,
        bool hooksReady,
        bool hasDummyLight,
        bool hasProjectorLight,
        bool hasAreaLight,
        bool hasDensityVolume,
        bool particleDensityEnabled,
        bool hasParticleSystem,
        bool transparencyEnabled,
        bool hasUnsupportedCookie,
        bool hasUnknownLightType)
    {
        HasCamera = hasCamera;
        ShadersReady = shadersReady;
        HooksReady = hooksReady;
        HasDummyLight = hasDummyLight;
        HasProjectorLight = hasProjectorLight;
        HasAreaLight = hasAreaLight;
        HasDensityVolume = hasDensityVolume;
        ParticleDensityEnabled = particleDensityEnabled;
        HasParticleSystem = hasParticleSystem;
        TransparencyEnabled = transparencyEnabled;
        HasUnsupportedCookie = hasUnsupportedCookie;
        HasUnknownLightType = hasUnknownLightType;
    }

    public bool HasCamera { get; }
    public bool ShadersReady { get; }
    public bool HooksReady { get; }
    public bool HasDummyLight { get; }
    public bool HasProjectorLight { get; }
    public bool HasAreaLight { get; }
    public bool HasDensityVolume { get; }
    public bool ParticleDensityEnabled { get; }
    public bool HasParticleSystem { get; }
    public bool TransparencyEnabled { get; }
    public bool HasUnsupportedCookie { get; }
    public bool HasUnknownLightType { get; }
}

public static class DxrHxPreflight
{
    public static DxrHxFallbackReason Evaluate(in DxrHxPreflightInput input)
    {
        if (!input.HasCamera)
            return DxrHxFallbackReason.MissingCamera;
        if (!input.ShadersReady)
            return DxrHxFallbackReason.MissingShaders;
        if (!input.HooksReady)
            return DxrHxFallbackReason.MissingHooks;
        if (input.HasDummyLight)
            return DxrHxFallbackReason.DummyLight;
        if (input.HasProjectorLight)
            return DxrHxFallbackReason.ProjectorLight;
        if (input.HasAreaLight)
            return DxrHxFallbackReason.AreaLight;
        if (input.HasDensityVolume)
            return DxrHxFallbackReason.DensityVolume;
        if (input.ParticleDensityEnabled)
            return DxrHxFallbackReason.ParticleDensity;
        if (input.HasParticleSystem)
            return DxrHxFallbackReason.VolumetricParticleSystem;
        if (input.TransparencyEnabled)
            return DxrHxFallbackReason.Transparency;
        if (input.HasUnsupportedCookie)
            return DxrHxFallbackReason.UnsupportedCookie;
        if (input.HasUnknownLightType)
            return DxrHxFallbackReason.UnknownLightType;
        return DxrHxFallbackReason.None;
    }
}

public enum DxrHxTakeoverStage
{
    Vanilla,
    Warming,
    Owned,
}

public static class DxrHxTakeoverPolicy
{
    public static DxrHxTakeoverStage Next(
        DxrHxTakeoverStage current,
        bool requested,
        DxrHxFallbackReason fallbackReason,
        bool outputReady)
    {
        if (!requested || fallbackReason != DxrHxFallbackReason.None)
            return DxrHxTakeoverStage.Vanilla;
        if (current == DxrHxTakeoverStage.Owned)
            return DxrHxTakeoverStage.Owned;
        return outputReady ? DxrHxTakeoverStage.Owned : DxrHxTakeoverStage.Warming;
    }
}

public enum DxrCelestialKind
{
    None,
    Sun,
    BrightSun,
    Moon,
    BloodMoon,
}

public static class DxrCelestialPolicy
{
    public static DxrCelestialKind Select(
        bool isNight,
        bool sunActive,
        bool brightSunActive,
        bool moonActive,
        bool bloodMoonActive)
    {
        if (isNight)
        {
            if (bloodMoonActive)
                return DxrCelestialKind.BloodMoon;
            if (moonActive)
                return DxrCelestialKind.Moon;
        }
        else
        {
            if (brightSunActive)
                return DxrCelestialKind.BrightSun;
            if (sunActive)
                return DxrCelestialKind.Sun;
        }

        return DxrCelestialKind.None;
    }
}

public readonly struct DxrHxOverride<T>
{
    public DxrHxOverride(bool custom, T cameraValue, T lightValue)
    {
        Custom = custom;
        CameraValue = cameraValue;
        LightValue = lightValue;
    }

    public bool Custom { get; }
    public T CameraValue { get; }
    public T LightValue { get; }
    public T Effective => Custom ? LightValue : CameraValue;
}

public readonly struct DxrHxLightStateInput
{
    public DxrHxLightStateInput(
        bool globalEnabled,
        bool categoryEnabled,
        bool blockEnabled,
        bool logicEnabled,
        bool onlineEnabled,
        bool distanceEnabled,
        bool directBudgetEnabled,
        bool volumetricBudgetEnabled,
        bool globalShadowsEnabled,
        bool categoryShadowsEnabled,
        bool lightShadowsEnabled,
        bool shadowBudgetEnabled)
    {
        GlobalEnabled = globalEnabled;
        CategoryEnabled = categoryEnabled;
        BlockEnabled = blockEnabled;
        LogicEnabled = logicEnabled;
        OnlineEnabled = onlineEnabled;
        DistanceEnabled = distanceEnabled;
        DirectBudgetEnabled = directBudgetEnabled;
        VolumetricBudgetEnabled = volumetricBudgetEnabled;
        GlobalShadowsEnabled = globalShadowsEnabled;
        CategoryShadowsEnabled = categoryShadowsEnabled;
        LightShadowsEnabled = lightShadowsEnabled;
        ShadowBudgetEnabled = shadowBudgetEnabled;
    }

    public bool GlobalEnabled { get; }
    public bool CategoryEnabled { get; }
    public bool BlockEnabled { get; }
    public bool LogicEnabled { get; }
    public bool OnlineEnabled { get; }
    public bool DistanceEnabled { get; }
    public bool DirectBudgetEnabled { get; }
    public bool VolumetricBudgetEnabled { get; }
    public bool GlobalShadowsEnabled { get; }
    public bool CategoryShadowsEnabled { get; }
    public bool LightShadowsEnabled { get; }
    public bool ShadowBudgetEnabled { get; }
}

public readonly struct DxrHxLightState
{
    public DxrHxLightState(bool volumetricEnabled, bool shadowsEnabled)
    {
        VolumetricEnabled = volumetricEnabled;
        ShadowsEnabled = shadowsEnabled;
    }

    public bool VolumetricEnabled { get; }
    public bool ShadowsEnabled { get; }
}

public static class DxrHxLightStatePolicy
{
    public static DxrHxLightState Evaluate(in DxrHxLightStateInput input)
    {
        bool enabled = input.GlobalEnabled &&
                       input.CategoryEnabled &&
                       input.BlockEnabled &&
                       input.LogicEnabled &&
                       input.OnlineEnabled &&
                       input.DistanceEnabled &&
                       input.DirectBudgetEnabled &&
                       input.VolumetricBudgetEnabled;
        bool shadows = enabled &&
                       input.GlobalShadowsEnabled &&
                       input.CategoryShadowsEnabled &&
                       input.LightShadowsEnabled &&
                       input.ShadowBudgetEnabled;
        return new DxrHxLightState(enabled, shadows);
    }
}
