using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

internal static class MeshLodPatches
{
    private sealed class ShadowState
    {
        public int Mode, Count, Generation, Frame;
        public bool Initialized, DontDouble, AlwaysDouble;
        public float SingleSide, OffDistance;
        public object? Meshes;
    }
    private sealed class ManagerState { public bool Failed; }
    private static readonly ConditionalWeakTable<LODManager, ManagerState> Managers = new ConditionalWeakTable<LODManager, ManagerState>();
    private static ConditionalWeakTable<CustomLOD, ShadowState> Shadows = new ConditionalWeakTable<CustomLOD, ShadowState>();
    private static readonly Action<LODManager> CollectViewers = (Action<LODManager>)
        AccessTools.Method(typeof(LODManager), "CollectViewerPositions").CreateDelegate(typeof(Action<LODManager>));
    private static int _generation;
    private static bool Enabled => PerformanceRuntime.Active && PerformanceRuntime.Options.EnableMeshLodOptimization;

    public static bool IndexCountPrefix(Mesh mesh, Dictionary<Mesh, int> ___triangleIndexCounts, ref int __result)
    {
        if (!Enabled) return true;
        if (mesh == null) { __result = 0; return false; }
        if (___triangleIndexCounts.TryGetValue(mesh, out __result)) return false;
        long count = 0;
        for (int index = 0; index < mesh.subMeshCount; index++)
        {
            if (mesh.GetTopology(index) != MeshTopology.Triangles) return true;
            count += mesh.GetIndexCount(index);
        }
        if (count > int.MaxValue) return true;
        __result = (int)count;
        ___triangleIndexCounts[mesh] = __result;
        return false;
    }

    public static bool UpdatePrefix(LODManager __instance, List<CustomLOD> ___SceneLODs,
        List<Vector3> ___viewerPositions, ref int ___CurrentLOD, ref int ___iterations, ref bool ___firstTime)
    {
        if (!Enabled || Managers.GetOrCreateValue(__instance).Failed) return true;
        if (PlayerManager.Instance.currentMaster == null || !PlayerManager.Instance.currentMaster.everythingLoaded) return false;
        try
        {
            CollectViewers(__instance);
            int processed = 0;
            long start = Stopwatch.GetTimestamp();
            for (int index = Math.Max(0, ___CurrentLOD); index < ___SceneLODs.Count; index++)
            {
                CustomLOD lod = ___SceneLODs[index];
                ___iterations++;
                if (lod != null)
                {
                    float distance = lod.GetLODDistance(___viewerPositions);
                    if (!lod.onlyDoShadows) lod.DoLODMesh(distance);
                    lod.DoLODShadows(distance);
                }
                processed++;
                if (MeshLodPolicy.ShouldYield(___firstTime, processed,
                    (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency))
                {
                    ___CurrentLOD = MeshLodPolicy.NextCursor(index, ___SceneLODs.Count);
                    if (___CurrentLOD == 0) ___iterations = 0;
                    return false;
                }
            }
            if (___firstTime && PlayerManager.Instance.currentMaster.allowPausing) ___firstTime = false;
            ___iterations = 0;
            ___CurrentLOD = 0;
            return false;
        }
        catch (Exception exception)
        {
            Managers.GetOrCreateValue(__instance).Failed = true;
            Invalidate();
            PerformanceRuntime.Logger.LogWarning($"Mesh LOD scheduler restored vanilla updates: {exception.GetBaseException().Message}");
            return true;
        }
    }

    public static bool ShadowPrefix(CustomLOD __instance, float distance, out bool __state)
    {
        __state = false;
        if (!Enabled) return true;
        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        int mode = MeshLodPolicy.ShadowMode(distance, settings.shadow_single_side_distance,
            settings.shadow_off_distance, __instance.dontDoubleShadow, __instance.alwaysDoubleShadow);
        ShadowState state = Shadows.GetOrCreateValue(__instance);
        bool changed = !state.Initialized || state.Generation != _generation || state.Mode != mode ||
            state.Count != __instance.meshes.Count || !ReferenceEquals(state.Meshes, __instance.meshes) ||
            state.SingleSide != settings.shadow_single_side_distance || state.OffDistance != settings.shadow_off_distance ||
            state.DontDouble != __instance.dontDoubleShadow || state.AlwaysDouble != __instance.alwaysDoubleShadow;
        if (!MeshLodPolicy.ShouldVerifyShadow(Time.frameCount, state.Frame, changed)) return false;
        state.Mode = mode;
        state.SingleSide = settings.shadow_single_side_distance;
        state.OffDistance = settings.shadow_off_distance;
        state.DontDouble = __instance.dontDoubleShadow;
        state.AlwaysDouble = __instance.alwaysDoubleShadow;
        state.Count = __instance.meshes.Count;
        state.Meshes = __instance.meshes;
        state.Generation = _generation;
        state.Initialized = false;
        __state = true;
        return true;
    }

    public static void ShadowPostfix(CustomLOD __instance, bool __state)
    {
        if (!__state) return;
        ShadowState state = Shadows.GetOrCreateValue(__instance);
        state.Frame = Time.frameCount;
        state.Initialized = true;
    }

    public static void Invalidate() { _generation++; Shadows = new ConditionalWeakTable<CustomLOD, ShadowState>(); }
    public static void StructurePostfix() => Invalidate();
}
