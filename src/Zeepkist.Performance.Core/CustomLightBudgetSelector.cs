using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public readonly struct CustomLightBudgetCandidate
{
    public CustomLightBudgetCandidate(
        int id,
        float score,
        bool directEligible,
        bool volumetricEligible,
        bool shadowEligible,
        int shadowFaceCost,
        bool retainDirect,
        bool retainVolumetric,
        bool retainShadow)
    {
        Id = id;
        Score = NormalizeScore(score);
        DirectEligible = directEligible;
        VolumetricEligible = volumetricEligible;
        ShadowEligible = shadowEligible;
        ShadowFaceCost = Math.Max(1, shadowFaceCost);
        RetainDirect = retainDirect;
        RetainVolumetric = retainVolumetric;
        RetainShadow = retainShadow;
    }

    public int Id { get; }
    public float Score { get; }
    public bool DirectEligible { get; }
    public bool VolumetricEligible { get; }
    public bool ShadowEligible { get; }
    public int ShadowFaceCost { get; }
    public bool RetainDirect { get; }
    public bool RetainVolumetric { get; }
    public bool RetainShadow { get; }

    private static float NormalizeScore(float score)
    {
        if (float.IsNaN(score) || score < 0f)
            return 0f;
        return float.IsPositiveInfinity(score) ? float.MaxValue : score;
    }
}

public static class CustomLightBudgetSelector
{
    public const float RetentionMultiplier = 1.15f;

    private static readonly IComparer<CustomLightBudgetCandidate> DirectComparer =
        new CandidateComparer(candidate => candidate.RetainDirect);
    private static readonly IComparer<CustomLightBudgetCandidate> VolumetricComparer =
        new CandidateComparer(candidate => candidate.RetainVolumetric);
    private static readonly IComparer<CustomLightBudgetCandidate> ShadowComparer =
        new CandidateComparer(candidate => candidate.RetainShadow);

    public static void Select(
        List<CustomLightBudgetCandidate> candidates,
        int maxDirectLights,
        int maxVolumetricLights,
        int maxShadowFaces,
        HashSet<int> directSelection,
        HashSet<int> volumetricSelection,
        HashSet<int> shadowSelection)
    {
        if (candidates == null)
            throw new ArgumentNullException(nameof(candidates));
        if (directSelection == null)
            throw new ArgumentNullException(nameof(directSelection));
        if (volumetricSelection == null)
            throw new ArgumentNullException(nameof(volumetricSelection));
        if (shadowSelection == null)
            throw new ArgumentNullException(nameof(shadowSelection));

        directSelection.Clear();
        volumetricSelection.Clear();
        shadowSelection.Clear();

        int directLimit = Math.Max(0, maxDirectLights);
        int volumetricLimit = Math.Max(0, maxVolumetricLights);
        int shadowFacesRemaining = Math.Max(0, maxShadowFaces);

        candidates.Sort(DirectComparer);
        for (int index = 0; index < candidates.Count && directSelection.Count < directLimit; index++)
        {
            CustomLightBudgetCandidate candidate = candidates[index];
            if (candidate.DirectEligible)
                directSelection.Add(candidate.Id);
        }

        candidates.Sort(VolumetricComparer);
        for (int index = 0; index < candidates.Count && volumetricSelection.Count < volumetricLimit; index++)
        {
            CustomLightBudgetCandidate candidate = candidates[index];
            if (candidate.VolumetricEligible && directSelection.Contains(candidate.Id))
                volumetricSelection.Add(candidate.Id);
        }

        candidates.Sort(ShadowComparer);
        for (int index = 0; index < candidates.Count && shadowFacesRemaining > 0; index++)
        {
            CustomLightBudgetCandidate candidate = candidates[index];
            if (!candidate.ShadowEligible || !directSelection.Contains(candidate.Id) ||
                candidate.ShadowFaceCost > shadowFacesRemaining)
                continue;

            shadowSelection.Add(candidate.Id);
            shadowFacesRemaining -= candidate.ShadowFaceCost;
        }
    }

    public static float CalculateInfluenceScore(float intensity, float radius, float distanceToVolume)
    {
        float safeIntensity = Math.Max(0f, intensity);
        float safeRadius = Math.Max(0f, radius);
        float safeDistance = Math.Max(1f, distanceToVolume);
        double score = (double)safeIntensity * safeRadius * safeRadius /
                       ((double)safeDistance * safeDistance);
        return score >= float.MaxValue ? float.MaxValue : (float)score;
    }

    public static float MaxScore(float current, float candidate)
        => candidate > current ? candidate : current;

    private sealed class CandidateComparer : IComparer<CustomLightBudgetCandidate>
    {
        private readonly Func<CustomLightBudgetCandidate, bool> _retained;

        public CandidateComparer(Func<CustomLightBudgetCandidate, bool> retained)
            => _retained = retained;

        public int Compare(CustomLightBudgetCandidate left, CustomLightBudgetCandidate right)
        {
            float leftScore = RankedScore(left.Score, _retained(left));
            float rightScore = RankedScore(right.Score, _retained(right));
            int scoreComparison = rightScore.CompareTo(leftScore);
            return scoreComparison != 0 ? scoreComparison : left.Id.CompareTo(right.Id);
        }

        private static float RankedScore(float score, bool retained)
            => retained && score > float.MaxValue / RetentionMultiplier
                ? float.MaxValue
                : retained
                    ? score * RetentionMultiplier
                    : score;
    }
}
