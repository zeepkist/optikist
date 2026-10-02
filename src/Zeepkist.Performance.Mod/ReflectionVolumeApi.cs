using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist;

// Call from main Unity thread. Register only finite, axis-aligned rooms matching actual walls.
public static class ReflectionVolumeApi
{
    private sealed class Volume : IDisposable
    {
        public Bounds Bounds;
        public void Dispose() => Volumes.Remove(this);
    }
    private static readonly List<Volume> Volumes = new List<Volume>(16);
    public static IDisposable Register(Bounds worldBounds)
    {
        if (!ReflectionVolumePolicy.ValidVolume(worldBounds.size.x, worldBounds.size.y, worldBounds.size.z) ||
            !Finite(worldBounds.center)) throw new ArgumentException("Reflection room bounds must be finite and positive.", nameof(worldBounds));
        if (Volumes.Count >= 16) throw new InvalidOperationException("At most 16 reflection rooms can be registered.");
        var volume = new Volume { Bounds = worldBounds }; Volumes.Add(volume); return volume;
    }
    internal static bool TryGet(Vector3 position, out Bounds bounds)
    {
        bool found = false; bounds = default; float smallest = float.MaxValue;
        foreach (var volume in Volumes)
        {
            var size = volume.Bounds.size; float area = size.x * size.y * size.z;
            if (!volume.Bounds.Contains(position) || area >= smallest) continue;
            bounds = volume.Bounds; smallest = area; found = true;
        }
        return found;
    }
    internal static void Clear() => Volumes.Clear();
    private static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
}
