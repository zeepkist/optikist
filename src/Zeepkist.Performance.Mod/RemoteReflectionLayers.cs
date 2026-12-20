using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class RemoteReflectionLayers
{
    // V18 cameras see both layers. Both realtime probe masks see Default and exclude Soapbox.
    // Keep the masks intact so local cars and unrelated scene geometry are unaffected.
    private const int DefaultLayer = 0;
    private const int SoapboxLayer = 9;
    private static readonly List<(GameObject Object, int Original, int Applied)> Changes = new();
    private static readonly List<Renderer> Renderers = new();
    private static bool? _show;

    public static void Refresh()
    {
        if (!PerformanceRuntime.Active || ReflectionSuppressionApi.IsSuppressed) return;
        bool show = PerformanceRuntime.Options.ShowOtherPlayerReflections;
        if (_show == show) return;
        Restore();
        _show = show;
        foreach (var ghost in Object.FindObjectsOfType<NetworkedZeepkistGhost>(true))
            Apply(ghost);
    }

    public static void Apply(NetworkedZeepkistGhost? ghost)
    {
        if (ghost == null || !_show.HasValue) return;
        ghost.GetComponentsInChildren(true, Renderers);
        foreach (Renderer renderer in Renderers)
        {
            if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
            GameObject obj = renderer.gameObject;
            int original = obj.layer;
            bool name = renderer.GetComponentInParent<DisplayPlayerName>(true) != null;
            int desired = TargetLayer(original, name, _show.Value);
            if (original == desired || obj.GetComponent<Collider>() != null) continue;
            Changes.Add((obj, original, desired));
            obj.layer = desired;
        }
        Renderers.Clear();
    }

    private static int TargetLayer(int original, bool name, bool show)
    {
        if (name) return SoapboxLayer;
        if (!show) return original == DefaultLayer ? SoapboxLayer : original;
        // Character, Character Head, Head Rest and online ragdolls also use excluded layers.
        return original is SoapboxLayer or 10 or 11 or 12 or 21 ? DefaultLayer : original;
    }

    public static void Prune() => Changes.RemoveAll(change => change.Object == null);

    public static void Restore()
    {
        foreach (var change in Changes)
            if (change.Object != null && change.Object.layer == change.Applied)
                change.Object.layer = change.Original;
        Changes.Clear();
        _show = null;
    }
}
