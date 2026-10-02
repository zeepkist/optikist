using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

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

public sealed class CustomLightBudgetWorkspace
{
    internal readonly List<CustomLightBudgetCandidate> Heap = new List<CustomLightBudgetCandidate>();
    internal readonly List<CustomLightBudgetCandidate> Admitted = new List<CustomLightBudgetCandidate>();
    internal readonly HashSet<int> Seen = new HashSet<int>();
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

    private static readonly Comparison<CustomLightBudgetCandidate> ShadowComparison = ShadowComparer.Compare;
    private static readonly Comparison<CustomLightBudgetCandidate> VolumetricComparison = VolumetricComparer.Compare;

    [ThreadStatic] private static CustomLightBudgetWorkspace? _workspace;

    public static void Select(List<CustomLightBudgetCandidate> candidates, int maxDirectLights,
        int maxVolumetricLights, int maxShadowFaces, HashSet<int> directSelection,
        HashSet<int> volumetricSelection, HashSet<int> shadowSelection)
        => Select(candidates, maxDirectLights, maxVolumetricLights, maxShadowFaces,
            directSelection, volumetricSelection, shadowSelection,
            _workspace ?? (_workspace = new CustomLightBudgetWorkspace()));

    public static void Select(List<CustomLightBudgetCandidate> candidates, int maxDirectLights,
        int maxVolumetricLights, int maxShadowFaces, HashSet<int> directSelection,
        HashSet<int> volumetricSelection, HashSet<int> shadowSelection,
        CustomLightBudgetWorkspace workspace, bool optimized = true)
        => Select(candidates, maxDirectLights, maxVolumetricLights, maxShadowFaces,
            directSelection, volumetricSelection, shadowSelection, workspace, optimized, false);

    // Runtime registry supplies unique IDs and does not consume the final input order.
    internal static void SelectUnique(List<CustomLightBudgetCandidate> candidates, int maxDirectLights,
        int maxVolumetricLights, int maxShadowFaces, HashSet<int> directSelection,
        HashSet<int> volumetricSelection, HashSet<int> shadowSelection,
        CustomLightBudgetWorkspace workspace, bool optimized = true)
        => Select(candidates, maxDirectLights, maxVolumetricLights, maxShadowFaces,
            directSelection, volumetricSelection, shadowSelection, workspace, optimized, true);

    private static void Select(List<CustomLightBudgetCandidate> candidates, int maxDirectLights,
        int maxVolumetricLights, int maxShadowFaces, HashSet<int> directSelection,
        HashSet<int> volumetricSelection, HashSet<int> shadowSelection,
        CustomLightBudgetWorkspace workspace, bool optimized, bool uniqueRuntimeInput)
    {
        if (candidates == null) throw new ArgumentNullException(nameof(candidates));
        if (directSelection == null) throw new ArgumentNullException(nameof(directSelection));
        if (volumetricSelection == null) throw new ArgumentNullException(nameof(volumetricSelection));
        if (shadowSelection == null) throw new ArgumentNullException(nameof(shadowSelection));
        if (workspace == null) throw new ArgumentNullException(nameof(workspace));
        workspace.Heap.Clear();
        workspace.Admitted.Clear();
        workspace.Seen.Clear();
        bool unique = true;
        if (optimized && !uniqueRuntimeInput)
            foreach (CustomLightBudgetCandidate candidate in candidates)
                if (!workspace.Seen.Add(candidate.Id)) { unique = false; break; }
        if (!optimized || !unique || ReferenceEquals(directSelection, volumetricSelection) ||
            ReferenceEquals(directSelection, shadowSelection) || ReferenceEquals(volumetricSelection, shadowSelection))
        {
            // List.Sort is unstable for equal keys. Retain the complete original sequence of
            // sorts for duplicate IDs, including its repeated shadow-face consumption.
            SelectLegacy(candidates, maxDirectLights, maxVolumetricLights, maxShadowFaces,
                directSelection, volumetricSelection, shadowSelection);
            return;
        }
        directSelection.Clear();
        volumetricSelection.Clear();
        shadowSelection.Clear();
        int directLimit = Math.Max(0, maxDirectLights);
        int volumeLimit = Math.Max(0, maxVolumetricLights);
        int faces = Math.Max(0, maxShadowFaces);
        List<CustomLightBudgetCandidate> heap = workspace.Heap;
        if (directLimit > 0)
        {
            foreach (CustomLightBudgetCandidate candidate in candidates)
            {
                if (!candidate.DirectEligible) continue;
                if (heap.Count < directLimit)
                {
                    heap.Add(candidate);
                    int child = heap.Count - 1;
                    while (child > 0)
                    {
                        int parent = (child - 1) / 2;
                        if (DirectComparer.Compare(heap[parent], heap[child]) >= 0) break;
                        Swap(heap, parent, child);
                        child = parent;
                    }
                }
                else if (DirectComparer.Compare(candidate, heap[0]) < 0)
                {
                    heap[0] = candidate;
                    SiftDown(heap);
                }
            }
        }
        foreach (CustomLightBudgetCandidate candidate in heap) directSelection.Add(candidate.Id);
        if (uniqueRuntimeInput)
        {
            workspace.Admitted.AddRange(heap);
            workspace.Admitted.Sort(ShadowComparison);
        }
        else
        {
            // Existing callers can observe the final shadow-sorted input list.
            candidates.Sort(ShadowComparison);
            foreach (CustomLightBudgetCandidate candidate in candidates)
                if (directSelection.Contains(candidate.Id)) workspace.Admitted.Add(candidate);
        }
        foreach (CustomLightBudgetCandidate candidate in workspace.Admitted)
        {
            if (faces <= 0) break;
            if (!candidate.ShadowEligible || candidate.ShadowFaceCost > faces) continue;
            shadowSelection.Add(candidate.Id);
            faces -= candidate.ShadowFaceCost;
        }
        workspace.Admitted.Sort(VolumetricComparison);
        foreach (CustomLightBudgetCandidate candidate in workspace.Admitted)
        {
            if (volumetricSelection.Count >= volumeLimit) break;
            if (candidate.VolumetricEligible) volumetricSelection.Add(candidate.Id);
        }
        workspace.Seen.Clear();
    }

    private static void Swap(List<CustomLightBudgetCandidate> heap, int left, int right)
    {
        CustomLightBudgetCandidate value = heap[left];
        heap[left] = heap[right];
        heap[right] = value;
    }

    private static void SiftDown(List<CustomLightBudgetCandidate> heap)
    {
        int parent = 0;
        while (parent * 2 + 1 < heap.Count)
        {
            int child = parent * 2 + 1;
            if (child + 1 < heap.Count && DirectComparer.Compare(heap[child + 1], heap[child]) > 0) child++;
            if (DirectComparer.Compare(heap[parent], heap[child]) >= 0) return;
            Swap(heap, parent, child);
            parent = child;
        }
    }

    private static void SelectLegacy(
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
