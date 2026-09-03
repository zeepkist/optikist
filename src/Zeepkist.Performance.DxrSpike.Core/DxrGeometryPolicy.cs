using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

public readonly struct DxrGeometryEligibilityInput
{
    public DxrGeometryEligibilityInput(
        bool sceneLoaded,
        bool active,
        bool rendererEnabled,
        bool hasMesh,
        bool opaque,
        bool excludedLayer,
        bool skinned,
        bool dynamicBody,
        bool proxy)
    {
        SceneLoaded = sceneLoaded;
        Active = active;
        RendererEnabled = rendererEnabled;
        HasMesh = hasMesh;
        Opaque = opaque;
        ExcludedLayer = excludedLayer;
        Skinned = skinned;
        DynamicBody = dynamicBody;
        Proxy = proxy;
    }

    public bool SceneLoaded { get; }
    public bool Active { get; }
    public bool RendererEnabled { get; }
    public bool HasMesh { get; }
    public bool Opaque { get; }
    public bool ExcludedLayer { get; }
    public bool Skinned { get; }
    public bool DynamicBody { get; }
    public bool Proxy { get; }
}

public static class DxrGeometryEligibility
{
    public static bool IsEligible(in DxrGeometryEligibilityInput input)
        => input.SceneLoaded &&
           input.Active &&
           input.RendererEnabled &&
           input.HasMesh &&
           input.Opaque &&
           !input.ExcludedLayer &&
           !input.Skinned &&
           !input.DynamicBody &&
           !input.Proxy;
}

public readonly struct DxrGeometryCandidate
{
    public DxrGeometryCandidate(int instanceId, float distanceSquared, int triangles)
    {
        InstanceId = instanceId;
        DistanceSquared = distanceSquared;
        Triangles = Math.Max(0, triangles);
    }

    public int InstanceId { get; }
    public float DistanceSquared { get; }
    public int Triangles { get; }
}

public static class DxrGeometrySelector
{
    public static int Select(
        IList<DxrGeometryCandidate> candidates,
        float radius,
        int triangleBudget,
        IList<int> selectedInstanceIds)
    {
        var ordered = new List<DxrGeometryCandidate>(candidates.Count);
        for (int index = 0; index < candidates.Count; index++)
            ordered.Add(candidates[index]);

        ordered.Sort(Compare);
        selectedInstanceIds.Clear();

        float radiusSquared = radius * radius;
        int selectedTriangles = 0;
        for (int index = 0; index < ordered.Count; index++)
        {
            DxrGeometryCandidate candidate = ordered[index];
            if (candidate.DistanceSquared > radiusSquared)
                break;
            if (candidate.Triangles == 0 || candidate.Triangles > triangleBudget - selectedTriangles)
                continue;

            selectedInstanceIds.Add(candidate.InstanceId);
            selectedTriangles += candidate.Triangles;
        }

        return selectedTriangles;
    }

    public static int Compare(DxrGeometryCandidate left, DxrGeometryCandidate right)
    {
        int distance = left.DistanceSquared.CompareTo(right.DistanceSquared);
        return distance != 0 ? distance : left.InstanceId.CompareTo(right.InstanceId);
    }
}
