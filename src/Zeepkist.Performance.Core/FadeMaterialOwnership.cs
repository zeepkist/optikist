using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

public static class FadeMaterialOwnership
{
    // Mutate caller-owned scratch storage, preserving slots changed by cosmetics or other mods.
    public static bool Restore<T>(List<T> current, T[] original, T? owned) where T : class
    {
        if (owned == null)
            return false;
        bool changed = false;
        for (int index = 0; index < Math.Min(current.Count, original.Length); index++)
        {
            if (!ReferenceEquals(current[index], owned) || ReferenceEquals(original[index], owned))
                continue;
            current[index] = original[index];
            changed = true;
        }
        return changed;
    }
}
