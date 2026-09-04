using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public enum DxrGeometryKind
{
    Static,
    Dynamic,
    Racer,
}

public enum DxrSurfaceKind
{
    Unsupported,
    Opaque,
    Cutout,
}

public readonly struct DxrDynamicCandidate
{
    public DxrDynamicCandidate(
        int instanceId,
        float distanceSquared,
        int triangles,
        bool visible,
        bool retained)
    {
        InstanceId = instanceId;
        DistanceSquared = Math.Max(0f, distanceSquared);
        Triangles = Math.Max(0, triangles);
        Visible = visible;
        Retained = retained;
    }

    public int InstanceId { get; }
    public float DistanceSquared { get; }
    public int Triangles { get; }
    public bool Visible { get; }
    public bool Retained { get; }
    public float Score => (Visible ? 2f : 1f) * (Retained ? 1.15f : 1f) / Math.Max(1f, DistanceSquared);
}

public static class DxrDynamicSelector
{
    public static int Select(
        List<DxrDynamicCandidate> candidates,
        int rendererBudget,
        int triangleBudget,
        IList<int> selectedInstanceIds)
    {
        candidates.Sort(Compare);
        selectedInstanceIds.Clear();

        int selectedTriangles = 0;
        int count = Math.Min(Math.Max(0, rendererBudget), candidates.Count);
        for (int index = 0; index < candidates.Count && selectedInstanceIds.Count < count; index++)
        {
            DxrDynamicCandidate candidate = candidates[index];
            if (candidate.Triangles == 0 || candidate.Triangles > triangleBudget - selectedTriangles)
                continue;

            selectedInstanceIds.Add(candidate.InstanceId);
            selectedTriangles += candidate.Triangles;
        }

        return selectedTriangles;
    }

    public static int Compare(DxrDynamicCandidate left, DxrDynamicCandidate right)
    {
        int score = right.Score.CompareTo(left.Score);
        return score != 0 ? score : left.InstanceId.CompareTo(right.InstanceId);
    }
}

public readonly struct DxrLightCandidate
{
    public DxrLightCandidate(int instanceId, float score, bool retained)
    {
        InstanceId = instanceId;
        Score = Math.Max(0f, score) * (retained ? 1.15f : 1f);
    }

    public int InstanceId { get; }
    public float Score { get; }
}

public static class DxrLightSelector
{
    public static int Compare(DxrLightCandidate left, DxrLightCandidate right)
    {
        int score = right.Score.CompareTo(left.Score);
        return score != 0 ? score : left.InstanceId.CompareTo(right.InstanceId);
    }
}

public static class DxrHistoryPolicy
{
    public static bool ShouldReset(
        bool cameraChanged,
        bool resolutionChanged,
        bool settingsChanged,
        bool sceneChanged,
        bool geometryChanged,
        float translationSquared,
        float translationThreshold,
        float rotationDegrees,
        float rotationThresholdDegrees)
        => cameraChanged ||
           resolutionChanged ||
           settingsChanged ||
           sceneChanged ||
           geometryChanged ||
           translationSquared >= translationThreshold * translationThreshold ||
           rotationDegrees >= rotationThresholdDegrees;
}
