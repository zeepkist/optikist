using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using HarmonyLib;
using System.Linq;
using System.Diagnostics;

namespace ZeepCentraal.Optikist;

// Contains value snapshots only. No Unity objects enter Execute.
internal sealed class NumericalJobs
{
    private struct Calculate : IJobParallelFor
    {
        [ReadOnly] public NativeArray<NumericCandidate> Candidates;
        [ReadOnly] public NativeArray<NumericViewer> Viewers;
        public NativeArray<NumericResult> Results;
        public int ViewerCount;
        public void Execute(int index)
        {
            NumericCandidate candidate = Candidates[index];
            NumericResult result = NumericalPolicy.Begin(candidate);
            for (int i = 0; i < ViewerCount; i++) NumericalPolicy.Accumulate(ref result, candidate, Viewers[i], i);
            NumericalPolicy.Finish(ref result, candidate);
            Results[index] = result;
        }
    }
    private static readonly List<NumericalJobs> Workspaces = new List<NumericalJobs>();
    private static bool _validated;
    private static int _generation;
    public static bool Enabled => _validated && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableNumericalJobs;
    private NativeArray<NumericCandidate> _candidates;
    private NativeArray<NumericViewer> _viewers;
    private NativeArray<NumericResult> _results;
    private JobHandle _handle;
    private bool _scheduled;
    private int _capturedGeneration, _frame;
    public readonly List<NumericCandidate> Inputs = new List<NumericCandidate>();
    public readonly List<NumericViewer> Views = new List<NumericViewer>();
    public readonly List<NumericResult> Results = new List<NumericResult>();
    private bool _registered;
    private bool _ready;
    internal static double LastPreparationMs { get; private set; }
    internal static double LastWaitMs { get; private set; }
    internal static int LastTimingFrame { get; private set; } = -1;
    public NumericalJobs() { }
    public static void Configure(bool validated) => _validated = validated;
    public static void ValidateContracts()
    {
        if (PatchContractRuntime.Method(typeof(LODManager), "GetLodSize", new[] { typeof(Transform) }) == null)
            throw new MissingMethodException(PatchContractRuntime.LastError);
        var distance = PatchContractRuntime.Method(typeof(CustomLOD), "GetLODDistance", new[] { typeof(List<Vector3>) })
            ?? throw new MissingMethodException(PatchContractRuntime.LastError);
        var instructions = PatchProcessor.GetOriginalInstructions(distance);
        foreach (var anchor in new[] {
            AccessTools.Method(typeof(Bounds), "Contains", new[] { typeof(Vector3) }),
            AccessTools.Method(typeof(Bounds), "ClosestPoint", new[] { typeof(Vector3) }),
            AccessTools.Method(typeof(Vector3), "Distance", new[] { typeof(Vector3), typeof(Vector3) }),
            AccessTools.Method(typeof(LODManager), "GetLodSize", new[] { typeof(Transform) }) })
            if (instructions.Count(instruction => instruction.Calls(anchor)) != 1)
                throw new InvalidOperationException("CustomLOD.GetLODDistance: expected one " + anchor.DeclaringType.Name + "." + anchor.Name + " anchor.");
        if (PatchContractRuntime.Method(typeof(CustomLOD), "GetTransform", Type.EmptyTypes) == null ||
            !PatchContractRuntime.ValidateFields(typeof(CustomLOD)))
            throw new InvalidOperationException(PatchContractRuntime.LastError);
    }
    public void Begin() { Complete(); _ready = false; Inputs.Clear(); Views.Clear(); Results.Clear(); }
    public bool Run() => Schedule() && CompleteResults();
    public bool Schedule()
    {
        Complete(); _ready = false;
        long start = Stopwatch.GetTimestamp();
        LastTimingFrame = Time.frameCount; LastWaitMs = 0;
        if (!_registered) { Workspaces.Add(this); _registered = true; }
        _capturedGeneration = _generation; _frame = Time.frameCount;
        if (!Enabled) return false;
        if (!JobBatchPolicy.UseJobs(Inputs.Count, JobBatchPolicy.NumericalThreshold))
        {
            for (int index = 0; index < Inputs.Count; index++)
            {
                NumericCandidate candidate = Inputs[index];
                NumericResult result = NumericalPolicy.Begin(candidate);
                for (int i = 0; i < Views.Count; i++) NumericalPolicy.Accumulate(ref result, candidate, Views[i], i);
                NumericalPolicy.Finish(ref result, candidate); Results.Add(result);
            }
            _ready = IsCurrent; LastPreparationMs = Elapsed(start); LastWaitMs = 0;
            return _ready;
        }
        try
        {
            Ensure(ref _candidates, Inputs.Count); Ensure(ref _results, Inputs.Count); Ensure(ref _viewers, Math.Max(1, Views.Count));
            for (int i = 0; i < Inputs.Count; i++) _candidates[i] = Inputs[i];
            for (int i = 0; i < Views.Count; i++) _viewers[i] = Views[i];
            _handle = new Calculate { Candidates = _candidates, Viewers = _viewers, Results = _results, ViewerCount = Views.Count }.Schedule(Inputs.Count, 32);
            _scheduled = true;
            JobHandle.ScheduleBatchedJobs();
            LastPreparationMs = Elapsed(start);
            return true;
        }
        catch (Exception exception)
        {
            Complete(); Dispose();
            PerformanceRuntime.Logger.LogWarning("Numerical jobs retained synchronous evaluation: " + exception.GetBaseException().Message);
            return false;
        }
    }
    public bool CompleteResults()
    {
        if (_ready) return IsCurrent;
        if (!_scheduled) return false;
        long start = Stopwatch.GetTimestamp();
        try
        {
            Complete(); LastWaitMs = Elapsed(start);
            if (!IsCurrent) return false;
            Results.Clear();
            for (int index = 0; index < Inputs.Count; index++) Results.Add(_results[index]);
            _ready = true; return true;
        }
        catch (Exception exception)
        {
            Dispose(); PerformanceRuntime.Logger.LogWarning("Numerical job completion retained synchronous evaluation: " + exception.GetBaseException().Message);
            return false;
        }
    }
    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
    public bool IsCurrent => JobBatchPolicy.CanApply(_capturedGeneration, _generation, _frame, Time.frameCount, Enabled);
    private static void Ensure<T>(ref NativeArray<T> buffer, int count) where T : struct
    {
        if (buffer.IsCreated && buffer.Length >= count) return;
        if (buffer.IsCreated) buffer.Dispose();
        int capacity = 128; while (capacity < count) capacity = checked(capacity * 2);
        buffer = new NativeArray<T>(capacity, Allocator.Persistent);
    }
    private void Complete() { if (_scheduled) { _handle.Complete(); _scheduled = false; } }
    private void Dispose()
    {
        Complete();
        if (_candidates.IsCreated) _candidates.Dispose();
        if (_viewers.IsCreated) _viewers.Dispose();
        if (_results.IsCreated) _results.Dispose();
        Begin();
    }
    public static void ReleaseAll()
    {
        _generation++;
        foreach (NumericalJobs workspace in Workspaces) { workspace.Dispose(); workspace._registered = false; }
        Workspaces.Clear();
    }
    public static NumericVector Vector(Vector3 value) => new NumericVector(value.x, value.y, value.z);
    public static NumericBounds Bounds(Bounds bounds) => new NumericBounds { Center = Vector(bounds.center), Extents = Vector(bounds.extents) };
    private static NumericPlane Plane(Plane value) => new NumericPlane { Normal = Vector(value.normal), Distance = value.distance };
    public static NumericViewer Viewer(Vector3 position, int mask, Plane[] planes) => new NumericViewer
    {
        Position = Vector(position), Mask = mask, P0 = Plane(planes[0]), P1 = Plane(planes[1]), P2 = Plane(planes[2]),
        P3 = Plane(planes[3]), P4 = Plane(planes[4]), P5 = Plane(planes[5])
    };
}
