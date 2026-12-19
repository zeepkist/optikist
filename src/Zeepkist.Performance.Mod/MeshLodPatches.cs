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
    private sealed class ManagerState { public bool Failed; public NumericalJobs? Jobs; }
    private static readonly ConditionalWeakTable<LODManager, ManagerState> Managers = new ConditionalWeakTable<LODManager, ManagerState>();
    private static ConditionalWeakTable<CustomLOD, ShadowState> Shadows = new ConditionalWeakTable<CustomLOD, ShadowState>();
    private static Action<LODManager> CollectViewers = null!;

    public static void Prepare()
    {
        var method = PatchContractRuntime.Method(typeof(LODManager), "CollectViewerPositions", Type.EmptyTypes)
            ?? throw new MissingMethodException(PatchContractRuntime.LastError);
        if (PatchContractRuntime.Method(typeof(CustomLOD), "GetLODDistance", new[] { typeof(List<Vector3>) }) == null)
            throw new MissingMethodException(PatchContractRuntime.LastError);
        CollectViewers = (Action<LODManager>)method.CreateDelegate(typeof(Action<LODManager>));
    }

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
        NumericalJobs? scheduled = null;
        try
        {
            CollectViewers(__instance);
            int processed = 0;
            long start = Stopwatch.GetTimestamp();
            ManagerState state = Managers.GetOrCreateValue(__instance);
            NumericalJobs? jobs = null;
            int first = Math.Max(0, ___CurrentLOD);
            int count = Math.Min(___SceneLODs.Count - first, ___firstTime ? int.MaxValue : MeshLodPolicy.MaximumEntriesPerFrame);
            if (NumericalJobs.Enabled && count >= JobBatchPolicy.NumericalThreshold)
            {
                jobs = state.Jobs ?? (state.Jobs = new NumericalJobs());
                jobs.Begin();
                foreach (Vector3 viewer in ___viewerPositions) jobs.Views.Add(new NumericViewer { Position = NumericalJobs.Vector(viewer) });
                for (int offset = 0; offset < count; offset++)
                {
                    CustomLOD item = ___SceneLODs[first + offset];
                    jobs.Inputs.Add(item == null ? default : new NumericCandidate { Id = item.GetInstanceID(), Work = NumericWork.Lod,
                        Bounds = NumericalJobs.Bounds(item.boundingbox), Scale = __instance.GetLodSize(item.GetTransform()), Dynamic = item.dynamic });
                }
                scheduled = jobs;
                if (!jobs.Schedule()) jobs = null;
            }
            for (int index = Math.Max(0, ___CurrentLOD); index < ___SceneLODs.Count; index++)
            {
                CustomLOD lod = ___SceneLODs[index];
                // First eight native LOD updates overlap worker calculation, within this same frame.
                if (jobs != null && index - first == 8 && !jobs.CompleteResults()) jobs = null;
                ___iterations++;
                if (lod != null)
                {
                    int resultIndex = index - first;
                    bool valid = jobs != null && jobs.IsCurrent && resultIndex < jobs.Results.Count &&
                        jobs.Results[resultIndex].Id == lod.GetInstanceID() && !jobs.Results[resultIndex].Uncertain &&
                        jobs.Inputs[resultIndex].Bounds.Matches(NumericalJobs.Bounds(lod.boundingbox)) &&
                        jobs.Inputs[resultIndex].Dynamic == lod.dynamic &&
                        jobs.Inputs[resultIndex].Scale == __instance.GetLodSize(lod.GetTransform());
                    if (valid && NearThreshold(jobs!.Results[resultIndex].Distance, jobs.Inputs[resultIndex])) valid = false;
                    float distance = valid ? jobs!.Results[resultIndex].Distance : lod.GetLODDistance(___viewerPositions);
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
        finally { scheduled?.CompleteResults(); }
    }

    private static bool NearThreshold(float distance, NumericCandidate snapshot)
    {
        BaseGameSettingsScriptableObject settings = PlayerManager.Instance.instellingen.Settings;
        NumericVector center = snapshot.Bounds.Center, extents = snapshot.Bounds.Extents;
        float magnitude = Math.Max(Math.Abs(center.X) + extents.X, Math.Max(Math.Abs(center.Y) + extents.Y, Math.Abs(center.Z) + extents.Z));
        float error = Math.Max(0.0001f, magnitude * 0.000001f / snapshot.Scale * (snapshot.Dynamic ? 2f : 1f));
        return Math.Abs(distance - 20f) <= error || Math.Abs(distance - settings.graphics_LOD1_distance) <= error ||
            Math.Abs(distance - settings.graphics_LOD2_distance) <= error || Math.Abs(distance - settings.graphics_LOD3_distance) <= error ||
            Math.Abs(distance - settings.shadow_single_side_distance) <= error || Math.Abs(distance - settings.shadow_off_distance) <= error;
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
