using System;

namespace ZeepCentraal.ZeepkistPerformance;

public enum DynamicOcclusionResult : byte
{
    Missing,
    OutsideFrustum,
    Visible,
    Occluded,
}

public readonly struct DynamicOcclusionObservation
{
    public DynamicOcclusionObservation(
        DynamicOcclusionResult result,
        int confirmations,
        int resultFrame,
        int generation)
    {
        Result = result;
        Confirmations = confirmations;
        ResultFrame = resultFrame;
        Generation = generation;
    }

    public DynamicOcclusionResult Result { get; }
    public int Confirmations { get; }
    public int ResultFrame { get; }
    public int Generation { get; }
}

public static class DynamicOcclusionPolicy
{
    public const int RequiredOccludedConfirmations = 2;

    public static DynamicOcclusionObservation ApplyResult(
        in DynamicOcclusionObservation previous,
        DynamicOcclusionResult result,
        int resultFrame,
        int generation)
    {
        if (result != DynamicOcclusionResult.Occluded)
            return new DynamicOcclusionObservation(result, 0, resultFrame, generation);

        int confirmations = previous.Generation == generation && previous.Result == DynamicOcclusionResult.Occluded
            ? Math.Min(RequiredOccludedConfirmations, previous.Confirmations + 1)
            : 1;
        return new DynamicOcclusionObservation(result, confirmations, resultFrame, generation);
    }

    public static bool IsConfirmedOccluded(
        in DynamicOcclusionObservation observation,
        int currentFrame,
        int generation,
        int queryIntervalFrames)
        => observation.Generation == generation &&
           observation.Result == DynamicOcclusionResult.Occluded &&
           observation.Confirmations >= RequiredOccludedConfirmations &&
           currentFrame - observation.ResultFrame <= MaximumResultAge(queryIntervalFrames);

    public static int MaximumResultAge(int queryIntervalFrames)
        => Math.Max(4, Math.Max(1, queryIntervalFrames) * 3);

    public static float DepthBias(float nearestDepth)
        => Math.Max(0.1f, Math.Max(0f, nearestDepth) * 0.002f);

    public static bool IsFullyOccluded(float maximumSceneDepth, float nearestCandidateDepth)
        => IsFinite(maximumSceneDepth) &&
           IsFinite(nearestCandidateDepth) &&
           nearestCandidateDepth > 0f &&
           maximumSceneDepth + DepthBias(nearestCandidateDepth) < nearestCandidateDepth;

    public static int SelectMip(int rectangleWidthPixels, int rectangleHeightPixels, int maximumMip)
    {
        int extent = Math.Max(1, Math.Max(rectangleWidthPixels, rectangleHeightPixels));
        int mip = 0;
        while (extent > 1 && mip < Math.Max(0, maximumMip))
        {
            extent = (extent + 1) >> 1;
            mip++;
        }
        return mip;
    }

    public static bool IsCameraConfigurationMatch(
        int resultWidth,
        int resultHeight,
        int currentWidth,
        int currentHeight,
        float resultFieldOfView,
        float currentFieldOfView)
        => resultWidth == currentWidth &&
           resultHeight == currentHeight &&
           Math.Abs(resultFieldOfView - currentFieldOfView) <= 0.01f;

    public static bool MustRemainVisible(
        bool crossesNearPlane,
        bool cameraInsideBounds,
        bool projectionIsFinite)
        => crossesNearPlane || cameraInsideBounds || !projectionIsFinite;

    public static bool ShouldAcceptResult(
        int resultSequence,
        int acceptedSequence,
        int resultGeneration,
        int currentGeneration,
        bool boundsMatch,
        bool cameraConfigurationMatches)
        => resultSequence > acceptedSequence &&
           resultGeneration == currentGeneration &&
           boundsMatch &&
           cameraConfigurationMatches;

    public static bool CanSuppressAcrossCameras(
        DynamicOcclusionObservation[] observations,
        bool[] relevantCameras,
        int currentFrame,
        int generation,
        int queryIntervalFrames)
    {
        if (observations == null) throw new ArgumentNullException(nameof(observations));
        if (relevantCameras == null) throw new ArgumentNullException(nameof(relevantCameras));
        if (observations.Length != relevantCameras.Length)
            throw new ArgumentException("Camera observation and relevance counts differ.");
        bool anyRelevant = false;
        for (int index = 0; index < observations.Length; index++)
        {
            if (!relevantCameras[index])
                continue;
            anyRelevant = true;
            if (!IsConfirmedOccluded(observations[index], currentFrame, generation, queryIntervalFrames))
                return false;
        }
        return anyRelevant;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

public readonly struct DynamicOcclusionRendererEligibilityInput
{
    public DynamicOcclusionRendererEligibilityInput(
        bool meshRenderer,
        bool active,
        bool enabled,
        bool hasMesh,
        bool hasMaterials,
        bool everyMaterialOpaqueOrCutout,
        bool hasPropertyBlock,
        bool forceRenderingOff,
        int shadowCastingMode)
    {
        MeshRenderer = meshRenderer;
        Active = active;
        Enabled = enabled;
        HasMesh = hasMesh;
        HasMaterials = hasMaterials;
        EveryMaterialOpaqueOrCutout = everyMaterialOpaqueOrCutout;
        HasPropertyBlock = hasPropertyBlock;
        ForceRenderingOff = forceRenderingOff;
        ShadowCastingMode = shadowCastingMode;
    }

    public bool MeshRenderer { get; }
    public bool Active { get; }
    public bool Enabled { get; }
    public bool HasMesh { get; }
    public bool HasMaterials { get; }
    public bool EveryMaterialOpaqueOrCutout { get; }
    public bool HasPropertyBlock { get; }
    public bool ForceRenderingOff { get; }
    public int ShadowCastingMode { get; }
}

public static class DynamicOcclusionEligibility
{
    // UnityEngine.Rendering.ShadowCastingMode: Off=0, On=1, TwoSided=2, ShadowsOnly=3.
    public static bool IsEligible(in DynamicOcclusionRendererEligibilityInput input)
        => input.MeshRenderer &&
           input.Active &&
           input.Enabled &&
           input.HasMesh &&
           input.HasMaterials &&
           input.EveryMaterialOpaqueOrCutout &&
           !input.HasPropertyBlock &&
           !input.ForceRenderingOff &&
           (input.ShadowCastingMode == 0 || input.ShadowCastingMode == 1);
}

public readonly struct DynamicOcclusionMaterialEligibilityInput
{
    public DynamicOcclusionMaterialEligibilityInput(
        bool renderTagOpaqueOrCutout,
        int renderQueue,
        bool transparentSurface,
        float standardBlendMode,
        bool alphaBlendKeyword,
        bool alphaPremultiplyKeyword,
        bool sourceBlendOpaque,
        bool destinationBlendOpaque)
    {
        RenderTagOpaqueOrCutout = renderTagOpaqueOrCutout;
        RenderQueue = renderQueue;
        TransparentSurface = transparentSurface;
        StandardBlendMode = standardBlendMode;
        AlphaBlendKeyword = alphaBlendKeyword;
        AlphaPremultiplyKeyword = alphaPremultiplyKeyword;
        SourceBlendOpaque = sourceBlendOpaque;
        DestinationBlendOpaque = destinationBlendOpaque;
    }

    public bool RenderTagOpaqueOrCutout { get; }
    public int RenderQueue { get; }
    public bool TransparentSurface { get; }
    public float StandardBlendMode { get; }
    public bool AlphaBlendKeyword { get; }
    public bool AlphaPremultiplyKeyword { get; }
    public bool SourceBlendOpaque { get; }
    public bool DestinationBlendOpaque { get; }
}

public static class DynamicOcclusionMaterialPolicy
{
    public const int TransparentRenderQueue = 3000;

    public static bool IsOpaqueOrCutout(in DynamicOcclusionMaterialEligibilityInput input)
        => input.RenderTagOpaqueOrCutout &&
           input.RenderQueue < TransparentRenderQueue &&
           !input.TransparentSurface &&
           input.StandardBlendMode < 1.5f &&
           !input.AlphaBlendKeyword &&
           !input.AlphaPremultiplyKeyword &&
           input.SourceBlendOpaque &&
           input.DestinationBlendOpaque;
}

public enum DynamicOcclusionSuppressionKind : byte
{
    None,
    ForceRenderingOff,
    ShadowsOnly,
}

public static class DynamicOcclusionSuppressionPolicy
{
    public static DynamicOcclusionSuppressionKind Select(int shadowCastingMode)
    {
        if (shadowCastingMode == 1)
            return DynamicOcclusionSuppressionKind.ShadowsOnly;
        return shadowCastingMode == 0
            ? DynamicOcclusionSuppressionKind.ForceRenderingOff
            : DynamicOcclusionSuppressionKind.None;
    }

    public static bool ShouldRestoreShadowMode(int originalMode, int currentMode)
        => originalMode == 1 && currentMode == 3;

    public static bool ShouldRestoreForceRenderingOff(bool originalValue, bool currentValue)
        => !originalValue && currentValue;
}

public readonly struct DynamicOcclusionQueryPriority : IComparable<DynamicOcclusionQueryPriority>
{
    public DynamicOcclusionQueryPriority(int id, bool suppressed, int lastQueryFrame, bool starved = false)
    {
        Id = id;
        Suppressed = suppressed;
        LastQueryFrame = lastQueryFrame;
        Starved = starved;
    }

    public int Id { get; }
    public bool Suppressed { get; }
    public int LastQueryFrame { get; }
    public bool Starved { get; }

    public int CompareTo(DynamicOcclusionQueryPriority other)
    {
        int result = other.Starved.CompareTo(Starved);
        if (result != 0)
            return result;
        result = other.Suppressed.CompareTo(Suppressed);
        if (result != 0)
            return result;
        result = LastQueryFrame.CompareTo(other.LastQueryFrame);
        return result != 0 ? result : Id.CompareTo(other.Id);
    }
}

public readonly struct DynamicOcclusionRectangle
{
    public DynamicOcclusionRectangle(int minimumX, int minimumY, int maximumX, int maximumY)
    {
        MinimumX = minimumX;
        MinimumY = minimumY;
        MaximumX = maximumX;
        MaximumY = maximumY;
    }

    public int MinimumX { get; }
    public int MinimumY { get; }
    public int MaximumX { get; }
    public int MaximumY { get; }
    public int Width => MaximumX - MinimumX + 1;
    public int Height => MaximumY - MinimumY + 1;

    public DynamicOcclusionRectangle ExpandAndClamp(int pixels, int resolution)
    {
        int maximum = Math.Max(0, resolution - 1);
        int padding = Math.Max(0, pixels);
        return new DynamicOcclusionRectangle(
            Math.Max(0, MinimumX - padding),
            Math.Max(0, MinimumY - padding),
            Math.Min(maximum, MaximumX + padding),
            Math.Min(maximum, MaximumY + padding));
    }
}
