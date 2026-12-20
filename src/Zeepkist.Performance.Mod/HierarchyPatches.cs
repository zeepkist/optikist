using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class HierarchyPatches
{
    public static bool Prefix(GameObject __0, ref List<GameObject> __result)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableMeshLodOptimization || __0 == null)
            return true;

        // The caller owns the result. Never share storage between different LODs.
        __result = new List<GameObject> { __0 };
        AppendChildren(__0.transform, __result);
        return false;
    }

    private static void AppendChildren(Transform parent, List<GameObject> result)
    {
        int count = parent.childCount;
        for (int i = 0; i < count; i++)
        {
            Transform child = parent.GetChild(i);
            GameObject item = child.gameObject;
            result.Add(item);
            if (child.childCount == 0) continue;
            // V18 adds each branch both as a child and as the root of its recursive list.
            result.Add(item);
            AppendChildren(child, result);
        }
    }
}
