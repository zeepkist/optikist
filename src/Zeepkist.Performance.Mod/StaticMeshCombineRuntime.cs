using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class StaticMeshCombineRuntime
{
    private const string LoadingLabel = "Combining static level meshes";
    private static readonly WaitForEndOfFrame EndOfFrame = new WaitForEndOfFrame();
    private static readonly FieldInfo? SceneLodsField = AccessTools.Field(typeof(LODManager), "SceneLODs");
    private static readonly Dictionary<Type, bool> UnsafeBehaviourTypes = new Dictionary<Type, bool>();
    private static readonly string[] UnsafeCallbacks =
    {
        "Update",
        "LateUpdate",
        "FixedUpdate",
        "OnAnimatorMove",
        "OnWillRenderObject",
        "OnRenderObject",
        "OnPreCull",
        "OnPreRender",
        "OnPostRender",
        "OnRenderImage",
        "OnBecameVisible",
        "OnBecameInvisible",
    };

    private static MethodInfo? _endStartMethod;
    private static bool _moduleValidated;
    private static int _generation;
    private static bool _building;
    private static SetupGame? _waitingSetup;
    private static SetupGame? _reentrySetup;
    private static BuildSession? _session;

    private static readonly FastLoadWorkers PreparationWorkers = new FastLoadWorkers(Environment.ProcessorCount);
    public static bool IsBuilding => _building;

    public static void ValidatePreparationContracts()
    {
        if (!PatchContractRuntime.ValidateFields(typeof(LODManager), typeof(StaticMeshCombiner), typeof(BlockProperties), typeof(GameMaster)))
            throw new InvalidOperationException(PatchContractRuntime.LastError);
        var combine = PatchContractRuntime.Method(typeof(StaticMeshCombiner), nameof(StaticMeshCombiner.CombineBlockMeshes), new[] { typeof(List<MeshFilter>), typeof(Vector3) });
        if (combine == null) throw new MissingMethodException(PatchContractRuntime.LastError);
        if (PatchContractRuntime.Method(typeof(CustomLOD), "CalculateBoundingBox", Type.EmptyTypes) == null)
            throw new MissingMethodException(PatchContractRuntime.LastError);
        var code = PatchProcessor.GetOriginalInstructions(combine);
        var anchor = AccessTools.Method(typeof(Mesh), nameof(Mesh.CombineMeshes), new[] { typeof(CombineInstance[]) });
        int matches = 0; foreach (var instruction in code) if (instruction.Calls(anchor)) matches++;
        if (matches != 1) throw new InvalidOperationException("StaticMeshCombiner.CombineBlockMeshes: expected one Mesh.CombineMeshes(CombineInstance[]) anchor.");
    }
    public static void SetupStoppedPrefix(SetupGame __instance)
    {
        if (ReferenceEquals(_waitingSetup, __instance)) AbortCurrent(false);
    }

    public static void ConfigureModule(MethodInfo? endStartMethod, bool validated)
    {
        _endStartMethod = validated ? endStartMethod : null;
        _moduleValidated = validated && endStartMethod != null;
    }

    public static bool InterceptEndStart(SetupGame setup)
    {
        if (ReferenceEquals(_reentrySetup, setup))
        {
            _reentrySetup = null;
            return true;
        }
        if (!ShouldSuppressNative())
            return true;
        if (_building && ReferenceEquals(_waitingSetup, setup))
            return false;

        AbortCurrent(false);
        int generation = ++_generation;
        _waitingSetup = setup;
        _building = true;
        _session = new BuildSession(setup, PerformanceRuntime.Options);
        try
        {
            setup.StartCoroutine(BuildLevel(setup, _session, generation));
            return false;
        }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogWarning($"Static mesh combining could not start: {exception.GetBaseException().Message}");
            _building = false;
            _waitingSetup = null;
            _session?.Restore();
            _session = null;
            return true;
        }
    }

    public static bool ShouldSuppressNative()
        => StaticMeshNativeBatchingPolicy.ShouldSuppress(
            PerformanceRuntime.Active,
            PerformanceRuntime.Options.EnableStaticLevelMeshCombining,
            _moduleValidated,
            SceneManager.GetActiveScene().name == "GameScene");

    public static void OnOptionsChanged()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableStaticLevelMeshCombining ||
            _building && _session != null && (_session.ChunkSize != PerformanceRuntime.Options.StaticMeshCombineChunkSize ||
                _session.MinimumRenderers != PerformanceRuntime.Options.StaticMeshCombineMinRenderers))
            AbortCurrent(true);
        else if (!PerformanceRuntime.Options.EnableThreadedMeshPreparation) _session?.CancelPreparation();
    }

    public static void SceneUnloaded(Scene scene)
    {
        if ((_waitingSetup != null && _waitingSetup.gameObject.scene == scene) ||
            (_session != null && _session.Scene == scene))
        {
            AbortCurrent(false);
        }
    }

    public static void Shutdown()
    {
        AbortCurrent(true);
        _moduleValidated = false;
        _endStartMethod = null;
        UnsafeBehaviourTypes.Clear();
    }

    private static IEnumerator BuildLevel(SetupGame setup, BuildSession session, int generation)
    {
        bool finalized = false;
        try
        {
            int budget = session.BuildBudgetMs;
            var frame = new Stopwatch();
            frame.Start();

            while (session.HasLogicTargetsToScan)
            {
                if (!session.TryScanNextLogicTarget(out string? error))
                {
                    FailAndResume(setup, session, generation, error!);
                    finalized = true;
                    yield break;
                }
                if (frame.ElapsedMilliseconds >= budget)
                {
                    SetLoadingStatus(setup, session.Progress("Discovering logic targets"));
                    yield return EndOfFrame;
                    frame.Restart();
                    if (generation != _generation) yield break;
                }
            }

            while (session.HasBlocksToScan)
            {
                if (!session.TryScanNextBlock(out string? error))
                {
                    FailAndResume(setup, session, generation, error!);
                    finalized = true;
                    yield break;
                }
                if (frame.ElapsedMilliseconds >= budget)
                {
                    SetLoadingStatus(setup, session.Progress("Discovering eligible blocks"));
                    yield return EndOfFrame;
                    frame.Restart();
                    if (generation != _generation) yield break;
                }
            }

            yield return EndOfFrame;
            if (generation != _generation) yield break;
            frame.Restart();
            while (session.HasFirstObservations)
            {
                session.ObserveNextFirst();
                if (frame.ElapsedMilliseconds >= budget)
                {
                    SetLoadingStatus(setup, session.Progress("Checking static state 1/2"));
                    yield return EndOfFrame;
                    frame.Restart();
                    if (generation != _generation) yield break;
                }
            }

            yield return EndOfFrame;
            if (generation != _generation) yield break;
            frame.Restart();
            while (session.HasSecondObservations)
            {
                session.ObserveNextSecond();
                if (frame.ElapsedMilliseconds >= budget)
                {
                    SetLoadingStatus(setup, session.Progress("Checking static state 2/2"));
                    yield return EndOfFrame;
                    frame.Restart();
                    if (generation != _generation) yield break;
                }
            }

            if (session.ThreadedPreparation)
            {
                if (!session.TryStartPreparation(out string? startError))
                {
                    FailAndResume(setup, session, generation, startError!);
                    finalized = true; yield break;
                }
                while (!session.PreparationCompleted)
                {
                    SetLoadingStatus(setup, session.Progress("Preparing combine groups on workers"));
                    yield return EndOfFrame;
                    if (generation != _generation) yield break;
                }
            }
            if (!(session.ThreadedPreparation ? session.TryAcceptPreparation(out string? groupingError) :
                session.TryCreateWork(out groupingError)))
            {
                FailAndResume(setup, session, generation, groupingError!);
                finalized = true;
                yield break;
            }

            frame.Restart();
            while (session.HasOutputsToBuild)
            {
                if (!session.TryBuildNextOutput(out string? error))
                {
                    FailAndResume(setup, session, generation, error!);
                    finalized = true;
                    yield break;
                }
                if (frame.ElapsedMilliseconds >= budget)
                {
                    SetLoadingStatus(setup, session.Progress("Building combined meshes"));
                    yield return EndOfFrame;
                    frame.Restart();
                    if (generation != _generation) yield break;
                }
            }

            if (!session.TryCommit(out string? commitError))
            {
                FailAndResume(setup, session, generation, commitError!);
                finalized = true;
                yield break;
            }

            PerformanceRuntime.Logger.LogInfo(
                $"Static mesh combining completed: {session.CombinedSourceCount} source renderers -> " +
                $"{session.OutputCount} chunk renderers ({session.CombinedVertexCount:N0} vertices).");
            DynamicOcclusionRuntime.InvalidateCandidates();
            FinishAndResume(setup, session, generation);
            finalized = true;
        }
        finally
        {
            if (!finalized && generation == _generation)
                FailAndResume(setup, session, generation, "build coroutine stopped unexpectedly");
        }
    }

    private static void FailAndResume(SetupGame setup, BuildSession session, int generation, string error)
    {
        PerformanceRuntime.Logger.LogWarning($"Static mesh combining cancelled; vanilla renderers restored: {error}");
        session.Restore();
        FinishAndResume(setup, session, generation);
    }

    private static void FinishAndResume(SetupGame setup, BuildSession session, int generation)
    {
        if (generation != _generation)
            return;
        _building = false;
        _waitingSetup = null;
        _session = session.HasCommittedOutputs ? session : null;
        InvokeEndStart(setup);
    }

    private static void AbortCurrent(bool resumeStart)
    {
        SetupGame? setup = _waitingSetup;
        bool wasBuilding = _building;
        _generation++;
        _building = false;
        _waitingSetup = null;
        _session?.Restore();
        _session = null;
        DynamicOcclusionRuntime.InvalidateCandidates();
        if (resumeStart && wasBuilding && setup != null)
            InvokeEndStart(setup);
    }

    private static void InvokeEndStart(SetupGame setup)
    {
        if (setup == null || _endStartMethod == null)
            return;
        _reentrySetup = setup;
        try
        {
            _endStartMethod.Invoke(setup, null);
        }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogError($"Failed to resume SetupGame.EndStart: {exception.GetBaseException()}");
        }
        finally
        {
            if (ReferenceEquals(_reentrySetup, setup))
                _reentrySetup = null;
        }
    }

    private static void SetLoadingStatus(SetupGame setup, string detail)
    {
        try
        {
            setup.LevelLoadingUI.SetLoadingStatus(LoadingLabel, detail);
        }
        catch
        {
            // Loading UI is diagnostic; mesh ownership must not depend on it.
        }
    }

    private static bool HasUnsafeCallbacks(Type type)
    {
        if (UnsafeBehaviourTypes.TryGetValue(type, out bool cached))
            return cached;
        Type? current = type;
        bool unsafeType = false;
        while (current != null && current != typeof(MonoBehaviour))
        {
            for (int index = 0; index < UnsafeCallbacks.Length; index++)
            {
                if (current.GetMethod(
                        UnsafeCallbacks[index],
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly,
                        null,
                        Type.EmptyTypes,
                        null) != null)
                {
                    unsafeType = true;
                    break;
                }
            }
            if (unsafeType)
                break;
            current = current.BaseType;
        }
        UnsafeBehaviourTypes[type] = unsafeType;
        return unsafeType;
    }

    private static StaticMeshRenderStateKey RenderKey(BlockProperties block, MeshRenderer meshRenderer)
    {
            CustomLOD? lod = block.optionalCustomLOD;
            return new StaticMeshRenderStateKey(
                (int)meshRenderer.shadowCastingMode,
                meshRenderer.receiveShadows,
                lod != null && lod.onlyDoShadows,
                lod != null && lod.dontDoubleShadow,
                lod != null && lod.alwaysDoubleShadow,
                (int)meshRenderer.lightProbeUsage,
                (int)meshRenderer.reflectionProbeUsage,
                meshRenderer.probeAnchor == null ? 0 : meshRenderer.probeAnchor.GetInstanceID(),
                meshRenderer.lightProbeProxyVolumeOverride == null ? 0 : meshRenderer.lightProbeProxyVolumeOverride.GetInstanceID(),
                meshRenderer.lightmapIndex,
                meshRenderer.realtimeLightmapIndex,
                meshRenderer.sortingLayerID,
                meshRenderer.sortingOrder,
                (int)meshRenderer.motionVectorGenerationMode,
                meshRenderer.allowOcclusionWhenDynamic,
                meshRenderer.rendererPriority,
                meshRenderer.renderingLayerMask,
                (int)meshRenderer.rayTracingMode,
                meshRenderer.staticShadowCaster);
    }

    private static NumericMatrix MatrixSnapshot(Matrix4x4 value) => new NumericMatrix {
        M00 = value.m00, M01 = value.m01, M02 = value.m02, M03 = value.m03,
        M10 = value.m10, M11 = value.m11, M12 = value.m12, M13 = value.m13,
        M20 = value.m20, M21 = value.m21, M22 = value.m22, M23 = value.m23,
        M30 = value.m30, M31 = value.m31, M32 = value.m32, M33 = value.m33 };
    private static Matrix4x4 MatrixFromSnapshot(NumericMatrix value) => new Matrix4x4 {
        m00 = value.M00, m01 = value.M01, m02 = value.M02, m03 = value.M03,
        m10 = value.M10, m11 = value.M11, m12 = value.M12, m13 = value.M13,
        m20 = value.M20, m21 = value.M21, m22 = value.M22, m23 = value.M23,
        m30 = value.M30, m31 = value.M31, m32 = value.M32, m33 = value.M33 };
    private static NumericVector4 VectorSnapshot(Vector4 value) => new NumericVector4 { X = value.x, Y = value.y, Z = value.z, W = value.w };
    private static Vector4 VectorFromSnapshot(NumericVector4 value) => new Vector4(value.X, value.Y, value.Z, value.W);

    private sealed class BuildSession
    {
        private readonly List<BlockProperties> _blocks;
        private readonly HashSet<string> _logicTargets = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<BlockCandidate> _candidates = new List<BlockCandidate>(1024);
        private readonly Dictionary<StaticMeshGroupKey, List<SourceEntry>> _groups =
            new Dictionary<StaticMeshGroupKey, List<SourceEntry>>();
        private readonly List<GroupEntry> _orderedGroups = new List<GroupEntry>();
        private readonly List<PartitionWork> _work = new List<PartitionWork>();
        private readonly List<OwnedOutput> _outputs = new List<OwnedOutput>();
        private readonly List<SourceRendererState> _sourceStates = new List<SourceRendererState>();
        private readonly List<CustomLOD> _deregisteredSourceLods = new List<CustomLOD>();
        private readonly List<StaticMeshPartitionCandidate> _partitionCandidates =
            new List<StaticMeshPartitionCandidate>();
        private readonly List<StaticMeshPartition> _partitions = new List<StaticMeshPartition>();

        private readonly List<SourceEntry> _preparationSources = new List<SourceEntry>();
        private CancellationTokenSource? _preparationCancellation;
        private Task<PreparedMeshGroup[]>? _preparationTask;

        private int _logicIndex;
        private int _blockIndex;
        private int _firstObservationIndex;
        private int _secondObservationIndex;
        private int _workIndex;
        private int _progressDone;
        private int _progressTotal;
        private bool _committed;
        private LODManager? _lodManager;

        public BuildSession(SetupGame setup, PerformanceOptions options)
        {
            Setup = setup;
            ChunkSize = options.StaticMeshCombineChunkSize;
            BuildBudgetMs = options.StaticMeshCombineBuildBudgetMs;
            MinimumRenderers = options.StaticMeshCombineMinRenderers;
            ThreadedPreparation = options.EnableThreadedMeshPreparation;
            Scene = setup.gameObject.scene;
            GameMaster? master = setup.GetComponent<GameMaster>();
            _blocks = master == null || master.allBlockPropertiesInThisLevel == null
                ? new List<BlockProperties>()
                : new List<BlockProperties>(master.allBlockPropertiesInThisLevel);
            _progressTotal = Math.Max(1, _blocks.Count * 4);
        }

        public SetupGame Setup { get; }
        public int ChunkSize { get; }
        public int BuildBudgetMs { get; }
        public int MinimumRenderers { get; }
        public bool ThreadedPreparation { get; }
        public bool PreparationCompleted => _preparationTask == null || _preparationTask.IsCompleted;
        public Scene Scene { get; }
        public bool HasLogicTargetsToScan => _logicIndex < _blocks.Count;
        public bool HasBlocksToScan => _blockIndex < _blocks.Count;
        public bool HasFirstObservations => _firstObservationIndex < _candidates.Count;
        public bool HasSecondObservations => _secondObservationIndex < _candidates.Count;
        public bool HasOutputsToBuild => _workIndex < _work.Count;
        public bool HasCommittedOutputs => _committed && _outputs.Count != 0;
        public int CombinedSourceCount => _sourceStates.Count;
        public int OutputCount => _outputs.Count;
        public int CombinedVertexCount { get; private set; }

        public string Progress(string stage)
            => $"{stage} ({Math.Min(_progressDone, _progressTotal)}/{_progressTotal})";

        public bool TryScanNextLogicTarget(out string? error)
        {
            error = null;
            try
            {
                BlockProperties block = _blocks[_logicIndex++];
                _progressDone++;
                if (block == null)
                    return true;
                BlockEdit_v18_C_Logic_Door[] doors =
                    block.GetComponentsInChildren<BlockEdit_v18_C_Logic_Door>(true);
                for (int index = 0; index < doors.Length; index++)
                {
                    BlockEdit_v18_C_Logic_Door door = doors[index];
                    AddTarget(door.currentUID1);
                    AddTarget(door.currentUID2);
                    AddTarget(door.currentUID3);
                    AddTarget(door.currentUID4);
                    AddTarget(door.currentUID5);
                    AddTarget(door.currentUID6);
                    AddTarget(door.currentUID7);
                    AddTarget(door.currentUID8);
                }
                return true;
            }
            catch (Exception exception)
            {
                error = $"logic-door scan failed: {exception.GetBaseException().Message}";
                return false;
            }
        }

        public bool TryScanNextBlock(out string? error)
        {
            error = null;
            try
            {
                BlockProperties block = _blocks[_blockIndex++];
                _progressDone++;
                if (TryCreateBlockCandidate(block, _logicTargets, ChunkSize, out BlockCandidate? candidate))
                    _candidates.Add(candidate!);
                return true;
            }
            catch (Exception exception)
            {
                error = $"block eligibility scan failed: {exception.GetBaseException().Message}";
                return false;
            }
        }

        public void ObserveNextFirst()
        {
            BlockCandidate candidate = _candidates[_firstObservationIndex++];
            candidate.Stable &= candidate.MatchesCurrent();
            _progressDone++;
        }

        public void ObserveNextSecond()
        {
            BlockCandidate candidate = _candidates[_secondObservationIndex++];
            candidate.Stable &= candidate.MatchesCurrent();
            _progressDone++;
        }

        public bool TryStartPreparation(out string? error)
        {
            error = null;
            try
            {
                var snapshots = new List<StaticMeshSourceSnapshot>();
                foreach (BlockCandidate block in _candidates)
                {
                    if (!block.Stable) continue;
                    foreach (SourceEntry source in block.Sources)
                    {
                        if (!source.MatchesCurrent()) throw new InvalidOperationException("source changed before preparation snapshot");
                        int index = _preparationSources.Count; _preparationSources.Add(source);
                        snapshots.Add(new StaticMeshSourceSnapshot {
                            SourceIndex = index, RendererId = source.Renderer.GetInstanceID(), MeshId = source.Mesh.GetInstanceID(),
                            VertexCount = source.Mesh.vertexCount, Key = source.GroupKey,
                            Transform = MatrixSnapshot(source.Renderer.transform.localToWorldMatrix),
                            Lightmap = VectorSnapshot(source.Renderer.lightmapScaleOffset),
                            RealtimeLightmap = VectorSnapshot(source.Renderer.realtimeLightmapScaleOffset) });
                    }
                }
                StaticMeshSourceSnapshot[] values = snapshots.ToArray();
                int minimum = MinimumRenderers, size = ChunkSize;
                _preparationCancellation = new CancellationTokenSource();
                CancellationToken token = _preparationCancellation.Token;
                // Capture only values/settings, never this session or any Unity owner.
                _preparationTask = PreparationWorkers.RunAsync(() => StaticMeshPreparation.Prepare(values, minimum, size, token), token);
                return true;
            }
            catch (Exception exception) { error = "combine snapshot failed: " + exception.GetBaseException().Message; return false; }
        }

        public bool TryAcceptPreparation(out string? error)
        {
            error = null;
            try
            {
                if (_preparationTask == null || !_preparationTask.IsCompleted) throw new InvalidOperationException("combine preparation is incomplete");
                if (_preparationTask.IsCanceled || !PerformanceRuntime.Options.EnableThreadedMeshPreparation)
                { DrainPreparation(); _preparationSources.Clear(); return TryCreateWork(out error); }
                PreparedMeshGroup[] prepared = _preparationTask.GetAwaiter().GetResult();
                foreach (PreparedMeshGroup item in prepared)
                {
                    var sources = new List<SourceEntry>(item.SourceIndices.Length);
                    foreach (int index in item.SourceIndices)
                    {
                        SourceEntry source = _preparationSources[index];
                        if (!source.MatchesCurrent()) throw new InvalidOperationException("source changed while preparation ran");
                        sources.Add(source);
                    }
                    var group = new GroupEntry(item.Key, sources, item);
                    _orderedGroups.Add(group);
                    foreach (StaticMeshPartition partition in item.Partitions) _work.Add(new PartitionWork(group, partition));
                }
                _progressTotal += _work.Count;
                DrainPreparation(); _preparationSources.Clear();
                return true;
            }
            catch (Exception exception)
            {
                DrainPreparation(); _preparationSources.Clear();
                // Failed preparation has not altered source state; recover with the original planner.
                _orderedGroups.Clear(); _work.Clear();
                PerformanceRuntime.Logger.LogWarning("Mesh preparation retained synchronous planning: " + exception.GetBaseException().Message);
                return TryCreateWork(out error);
            }
        }

        public void CancelPreparation() => _preparationCancellation?.Cancel();
        private void DrainPreparation()
        {
            CancelPreparation();
            if (_preparationTask != null)
            {
                try { _preparationTask.GetAwaiter().GetResult(); }
                catch { if (_preparationTask.IsFaulted) _ = _preparationTask.Exception; }
                _preparationTask = null;
            }
            _preparationCancellation?.Dispose(); _preparationCancellation = null;
        }

        public bool TryCreateWork(out string? error)
        {
            error = null;
            try
            {
                for (int blockIndex = 0; blockIndex < _candidates.Count; blockIndex++)
                {
                    BlockCandidate block = _candidates[blockIndex];
                    if (!block.Stable)
                        continue;
                    for (int sourceIndex = 0; sourceIndex < block.Sources.Count; sourceIndex++)
                    {
                        SourceEntry source = block.Sources[sourceIndex];
                        if (!_groups.TryGetValue(source.GroupKey, out List<SourceEntry>? group))
                        {
                            group = new List<SourceEntry>();
                            _groups.Add(source.GroupKey, group);
                        }
                        group.Add(source);
                    }
                }

                foreach (KeyValuePair<StaticMeshGroupKey, List<SourceEntry>> pair in _groups)
                {
                    pair.Value.Sort(CompareSources);
                    _orderedGroups.Add(new GroupEntry(pair.Key, pair.Value));
                }
                _orderedGroups.Sort(CompareGroups);

                for (int groupIndex = 0; groupIndex < _orderedGroups.Count; groupIndex++)
                {
                    GroupEntry group = _orderedGroups[groupIndex];
                    _partitionCandidates.Clear();
                    for (int index = 0; index < group.Sources.Count; index++)
                    {
                        SourceEntry source = group.Sources[index];
                        _partitionCandidates.Add(new StaticMeshPartitionCandidate(
                            source.Renderer.GetInstanceID(),
                            source.Mesh.vertexCount));
                    }
                    StaticMeshPartitioner.Partition(
                        _partitionCandidates,
                        MinimumRenderers,
                        StaticMeshChunkPolicy.MaximumVertices,
                        _partitions);
                    for (int index = 0; index < _partitions.Count; index++)
                        _work.Add(new PartitionWork(group, _partitions[index]));
                }
                _progressTotal += _work.Count;
                return true;
            }
            catch (Exception exception)
            {
                error = $"deterministic grouping failed: {exception.GetBaseException().Message}";
                return false;
            }
        }

        public bool TryBuildNextOutput(out string? error)
        {
            error = null;
            try
            {
                PartitionWork work = _work[_workIndex++];
                for (int index = 0; index < work.Partition.Count; index++)
                    if (!work.Group.Sources[work.Partition.StartIndex + index].MatchesCurrent())
                        throw new InvalidOperationException("source renderer changed before combined mesh creation");
                _progressDone++;
                OwnedOutput output = CreateOutput(work, ChunkSize);
                _outputs.Add(output);
                CombinedVertexCount += output.Mesh.vertexCount;
                return true;
            }
            catch (Exception exception)
            {
                error = $"combined mesh creation failed: {exception.GetBaseException().Message}";
                return false;
            }
        }

        public bool TryCommit(out string? error)
        {
            error = null;
            try
            {
                if (_outputs.Count == 0)
                    return true;
                for (int index = 0; index < _outputs.Count; index++)
                {
                    OwnedOutput output = _outputs[index];
                    for (int sourceIndex = 0; sourceIndex < output.Sources.Count; sourceIndex++)
                    {
                        SourceEntry source = output.Sources[sourceIndex];
                        if (!source.MatchesCurrent())
                            throw new InvalidOperationException("source renderer changed after stability observations");
                        _sourceStates.Add(new SourceRendererState(source.Renderer, source.Renderer.enabled));
                    }
                }

                LODManager? manager = UnityEngine.Object.FindObjectOfType<LODManager>();
                if (manager == null)
                    throw new InvalidOperationException("LODManager was unavailable");
                _lodManager = manager;
                var registered = SceneLodsField?.GetValue(manager) as List<CustomLOD>;
                var seenLods = new HashSet<CustomLOD>();
                for (int index = 0; index < _outputs.Count; index++)
                {
                    OwnedOutput output = _outputs[index];
                    for (int sourceIndex = 0; sourceIndex < output.Sources.Count; sourceIndex++)
                    {
                        CustomLOD? lod = output.Sources[sourceIndex].Block.optionalCustomLOD;
                        if (lod != null && seenLods.Add(lod) && registered != null && registered.Contains(lod))
                        {
                            manager.Deregister(lod);
                            _deregisteredSourceLods.Add(lod);
                        }
                    }
                    manager.Register(output.Lod);
                }

                for (int index = 0; index < _sourceStates.Count; index++)
                {
                    if (_sourceStates[index].Renderer != null)
                        _sourceStates[index].Renderer.enabled = false;
                }
                for (int index = 0; index < _outputs.Count; index++)
                    _outputs[index].Renderer.enabled = true;
                _committed = true;
                // Outputs own the restoration identities; release temporary preparation storage.
                _groups.Clear(); _orderedGroups.Clear(); _work.Clear(); _partitionCandidates.Clear(); _partitions.Clear();
                _candidates.Clear(); _blocks.Clear(); _logicTargets.Clear();
                return true;
            }
            catch (Exception exception)
            {
                error = $"combined renderer activation failed: {exception.GetBaseException().Message}";
                Restore();
                return false;
            }
        }

        public void Restore()
        {
            DrainPreparation();
            _preparationSources.Clear();
            LODManager? manager = _lodManager;
            for (int index = 0; index < _outputs.Count; index++)
            {
                OwnedOutput output = _outputs[index];
                if (output.Renderer != null)
                    output.Renderer.enabled = false;
                if (manager != null && output.Lod != null)
                    manager.Deregister(output.Lod);
            }
            for (int index = 0; index < _sourceStates.Count; index++)
            {
                SourceRendererState source = _sourceStates[index];
                if (source.Renderer != null)
                    source.Renderer.enabled = source.Enabled;
            }
            if (manager != null)
            {
                for (int index = 0; index < _deregisteredSourceLods.Count; index++)
                {
                    CustomLOD lod = _deregisteredSourceLods[index];
                    if (lod != null)
                        manager.Register(lod);
                }
            }
            for (int index = 0; index < _outputs.Count; index++)
            {
                OwnedOutput output = _outputs[index];
                if (output.Root != null)
                    UnityEngine.Object.Destroy(output.Root);
                if (output.Mesh != null)
                    UnityEngine.Object.Destroy(output.Mesh);
            }
            _outputs.Clear();
            _sourceStates.Clear();
            _deregisteredSourceLods.Clear();
            _lodManager = null;
            _committed = false;
        }

        private static bool TryCreateBlockCandidate(
            BlockProperties block,
            HashSet<string> logicTargets,
            int chunkSize,
            out BlockCandidate? candidate)
        {
            candidate = null;
            if (block == null)
                return false;
            Component[] components = block.GetComponentsInChildren<Component>(true);
            bool forbiddenComponent = false;
            bool unsafeBehaviour = false;
            bool logicBlock = false;
            for (int index = 0; index < components.Length; index++)
            {
                Component component = components[index];
                if (component == null)
                    continue;
                if (component is BlockEdit_v18_C_Logic_Base)
                    logicBlock = true;
                if (component is Rigidbody || component is Joint || component is Animator ||
                    component is Animation || component is Light || component is ReflectionProbe ||
                    component is SkinnedMeshRenderer || component is ParticleSystem ||
                    component is TrailRenderer || component is LineRenderer || component is TMP_Text)
                {
                    forbiddenComponent = true;
                }
                if (component is Behaviour behaviour && behaviour.enabled && !(component is BlockProperties) &&
                    HasUnsafeCallbacks(component.GetType()))
                {
                    unsafeBehaviour = true;
                }
            }

            bool physicsResolved = TryResolvePhysicsMaterial(block, out PhysicMaterial? physicsMaterial);
            Renderer[] renderers = block.GetComponentsInChildren<Renderer>(true);
            var sources = new List<SourceEntry>(renderers.Length);
            bool rendererFailure = renderers.Length == 0;
            for (int index = 0; index < renderers.Length && !rendererFailure; index++)
            {
                if (!TryCreateSourceEntry(block, renderers[index], physicsMaterial, chunkSize, out SourceEntry? source))
                    rendererFailure = true;
                else
                    sources.Add(source!);
            }

            bool special = block.isStart || block.isFinish || block.isCheckpoint || block.isPodium || block.isFan;
            bool switchingLod = block.optionalCustomLOD != null && !block.optionalCustomLOD.onlyDoShadows;
            var input = new StaticMeshBlockEligibilityInput(
                block.gameObject.scene.name == "GameScene" && block.gameObject.scene.isLoaded,
                block.isEditor,
                special,
                block.placeDynamic,
                logicBlock,
                !string.IsNullOrEmpty(block.UID) && logicTargets.Contains(block.UID),
                forbiddenComponent,
                unsafeBehaviour,
                switchingLod,
                rendererFailure,
                !physicsResolved);
            if (!StaticMeshEligibility.IsBlockEligible(input))
                return false;
            candidate = new BlockCandidate(sources);
            return true;
        }

        private static bool TryCreateSourceEntry(
            BlockProperties block,
            Renderer renderer,
            PhysicMaterial? physicsMaterial,
            int chunkSize,
            out SourceEntry? source)
        {
            source = null;
            MeshRenderer? meshRenderer = renderer as MeshRenderer;
            MeshFilter? filter = meshRenderer == null ? null : meshRenderer.GetComponent<MeshFilter>();
            Mesh? mesh = filter == null ? null : filter.sharedMesh;
            Material[] materials = meshRenderer == null ? Array.Empty<Material>() : meshRenderer.sharedMaterials;
            Material? material = materials.Length == 1 ? materials[0] : null;
            Matrix4x4 matrix = renderer.transform.localToWorldMatrix;
            Bounds bounds = renderer.bounds;
            bool finite = IsFinite(matrix);
            bool mirrored = finite && matrix.determinant <= 0f;
            bool opaque = material != null && IsOpaqueOrCutout(material);
            var eligibility = new StaticMeshRendererEligibilityInput(
                meshRenderer != null,
                renderer.gameObject.activeInHierarchy,
                renderer.enabled,
                renderer.forceRenderingOff,
                mesh != null && mesh.isReadable,
                mesh != null && mesh.subMeshCount == 1,
                materials.Length == 1 && material != null,
                opaque,
                renderer.HasPropertyBlock(),
                material != null && StaticMeshCombiner.forbiddenMaterials.Contains(material),
                finite,
                mirrored,
                bounds.size.x < chunkSize && bounds.size.z < chunkSize);
            if (!StaticMeshEligibility.IsRendererEligible(eligibility) || meshRenderer == null ||
                filter == null || mesh == null || material == null)
            {
                return false;
            }

            int chunkX = StaticMeshChunkPolicy.Coordinate(bounds.center.x, chunkSize);
            int chunkZ = StaticMeshChunkPolicy.Coordinate(bounds.center.z, chunkSize);
            StaticMeshRenderStateKey renderState = RenderKey(block, meshRenderer);
            var key = new StaticMeshGroupKey(
                chunkX,
                chunkZ,
                material.GetInstanceID(),
                physicsMaterial == null ? 0 : physicsMaterial.GetInstanceID(),
                meshRenderer.gameObject.layer,
                meshRenderer.gameObject.tag,
                renderState);
            source = new SourceEntry(block, filter, meshRenderer, mesh, material, physicsMaterial, key, bounds);
            return true;
        }

        private static bool TryResolvePhysicsMaterial(BlockProperties block, out PhysicMaterial? material)
        {
            material = null;
            bool assigned = false;
            Collider[] colliders = block.GetComponentsInChildren<Collider>(true);
            for (int index = 0; index < colliders.Length; index++)
            {
                PhysicMaterial? current = colliders[index].sharedMaterial;
                if (!assigned)
                {
                    material = current;
                    assigned = true;
                }
                else if (material != current)
                {
                    material = null;
                    return false;
                }
            }
            return true;
        }

        private OwnedOutput CreateOutput(PartitionWork work, int chunkSize)
        {
            StaticMeshPartition partition = work.Partition;
            List<SourceEntry> sources = work.Group.Sources;
            SourceEntry first = sources[partition.StartIndex];
            Vector3 center = new Vector3(
                (work.Group.Key.ChunkX + 0.5f) * chunkSize,
                0f,
                (work.Group.Key.ChunkZ + 0.5f) * chunkSize);
            var root = new GameObject(
                $"[ZeepCentraal Combined] {work.Group.Key.ChunkX},{work.Group.Key.ChunkZ} {first.Material.name}");
            Mesh? mesh = null;
            try
            {
                if (root.scene != Scene)
                    SceneManager.MoveGameObjectToScene(root, Scene);
                root.AddComponent<StaticMeshCombineOwned>();
                root.transform.position = center;
                root.transform.rotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;
                root.layer = first.Renderer.gameObject.layer;
                root.tag = first.Renderer.gameObject.tag;
                root.isStatic = true;

                var combines = new CombineInstance[partition.Count];
                Matrix4x4 worldToLocal = root.transform.worldToLocalMatrix;
                var outputSources = new List<SourceEntry>(partition.Count);
                bool hasLightmapData = IsValidLightmapIndex(first.Renderer.lightmapIndex) ||
                    IsValidLightmapIndex(first.Renderer.realtimeLightmapIndex);
                for (int index = 0; index < partition.Count; index++)
                {
                    SourceEntry source = sources[partition.StartIndex + index];
                    combines[index].mesh = source.Mesh;
                    combines[index].subMeshIndex = 0;
                    PreparedMeshGroup? prepared = work.Group.Prepared;
                    int preparedIndex = partition.StartIndex + index;
                    combines[index].transform = prepared == null ? worldToLocal * source.Renderer.transform.localToWorldMatrix : MatrixFromSnapshot(prepared.Transforms[preparedIndex]);
                    combines[index].lightmapScaleOffset = prepared == null ? source.Renderer.lightmapScaleOffset : VectorFromSnapshot(prepared.Lightmaps[preparedIndex]);
                    combines[index].realtimeLightmapScaleOffset = prepared == null ? source.Renderer.realtimeLightmapScaleOffset : VectorFromSnapshot(prepared.RealtimeLightmaps[preparedIndex]);
                    outputSources.Add(source);
                }

                mesh = new Mesh
                {
                    name = $"[ZeepCentraal Combined Mesh] {work.Group.Key.ChunkX},{work.Group.Key.ChunkZ}",
                    indexFormat = IndexFormat.UInt16,
                };
                mesh.CombineMeshes(combines, true, true, hasLightmapData);
                if (mesh.vertexCount > StaticMeshChunkPolicy.MaximumVertices)
                    throw new InvalidOperationException($"combined mesh exceeded {StaticMeshChunkPolicy.MaximumVertices:N0} vertices");
                mesh.UploadMeshData(true);

                MeshFilter filter = root.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                MeshRenderer renderer = root.AddComponent<MeshRenderer>();
                renderer.enabled = false;
                CopyRendererState(first.Renderer, renderer);
                renderer.sharedMaterial = first.Material;

                CustomLOD lod = root.AddComponent<CustomLOD>();
                lod.onlyDoShadows = true;
                lod.dynamic = false;
                lod.dontDoubleShadow = work.Group.Key.RenderState.DontDoubleShadow;
                lod.alwaysDoubleShadow = work.Group.Key.RenderState.AlwaysDoubleShadow;
                lod.meshes.Add(new CustomLODObject
                {
                    origin = root.name,
                    filter = filter,
                    renderer = renderer,
                    LOD_0 = mesh,
                    LOD_1 = mesh,
                    LOD_2 = mesh,
                    LOD_3 = mesh,
                });
                lod.CalculateBoundingBox();
                return new OwnedOutput(root, mesh, renderer, lod, outputSources);
            }
            catch
            {
                if (root != null)
                    UnityEngine.Object.Destroy(root);
                if (mesh != null)
                    UnityEngine.Object.Destroy(mesh);
                throw;
            }
        }

        private static void CopyRendererState(MeshRenderer source, MeshRenderer target)
        {
            target.shadowCastingMode = source.shadowCastingMode;
            target.receiveShadows = source.receiveShadows;
            target.lightProbeUsage = source.lightProbeUsage;
            target.reflectionProbeUsage = source.reflectionProbeUsage;
            target.probeAnchor = source.probeAnchor;
            target.lightProbeProxyVolumeOverride = source.lightProbeProxyVolumeOverride;
            target.lightmapIndex = source.lightmapIndex;
            target.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
            target.realtimeLightmapIndex = source.realtimeLightmapIndex;
            target.realtimeLightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
            target.sortingLayerID = source.sortingLayerID;
            target.sortingOrder = source.sortingOrder;
            target.motionVectorGenerationMode = source.motionVectorGenerationMode;
            target.allowOcclusionWhenDynamic = source.allowOcclusionWhenDynamic;
            target.rendererPriority = source.rendererPriority;
            target.renderingLayerMask = source.renderingLayerMask;
            target.rayTracingMode = source.rayTracingMode;
            target.staticShadowCaster = source.staticShadowCaster;
        }

        private static bool IsValidLightmapIndex(int index) => index >= 0 && index < 0xfffe;

        private static int CompareSources(SourceEntry left, SourceEntry right)
            => left.Renderer.GetInstanceID().CompareTo(right.Renderer.GetInstanceID());

        private static int CompareGroups(GroupEntry left, GroupEntry right) => left.Key.CompareTo(right.Key);

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int index = 0; index < 16; index++)
            {
                float value = matrix[index];
                if (float.IsNaN(value) || float.IsInfinity(value))
                    return false;
            }
            return true;
        }

        private static bool IsOpaqueOrCutout(Material material)
        {
            if (material.shader == null || material.IsKeywordEnabled("_ALPHABLEND_ON") ||
                material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") ||
                (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.01f))
            {
                return false;
            }
            bool cutout = material.IsKeywordEnabled("_ALPHATEST_ON") || material.renderQueue == 2450 ||
                string.Equals(material.GetTag("RenderType", false, string.Empty), "TransparentCutout", StringComparison.OrdinalIgnoreCase);
            if (cutout)
                return true;
            string renderType = material.GetTag("RenderType", false, "Opaque");
            return material.renderQueue <= 2450 &&
                (!material.HasProperty("_Mode") || material.GetFloat("_Mode") <= 0.01f) &&
                (string.Equals(renderType, "Opaque", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(renderType));
        }

        private void AddTarget(string uid)
        {
            if (!string.IsNullOrEmpty(uid))
                _logicTargets.Add(uid);
        }
    }

    private sealed class BlockCandidate
    {
        public BlockCandidate(List<SourceEntry> sources) => Sources = sources;

        public List<SourceEntry> Sources { get; }
        public bool Stable { get; set; } = true;

        public bool MatchesCurrent()
        {
            for (int index = 0; index < Sources.Count; index++)
            {
                if (!Sources[index].MatchesCurrent())
                    return false;
            }
            return true;
        }
    }

    private sealed class SourceEntry
    {
        private readonly Matrix4x4 _matrix;
        private readonly int _vertexCount;
        private readonly bool _active;
        private readonly bool _enabled;
        private readonly bool _forceRenderingOff;
        private readonly Vector4 _lightmapScaleOffset;
        private readonly Vector4 _realtimeLightmapScaleOffset;
        private readonly Vector3 _boundsCenter;
        private readonly Vector3 _boundsSize;

        public SourceEntry(
            BlockProperties block,
            MeshFilter filter,
            MeshRenderer renderer,
            Mesh mesh,
            Material material,
            PhysicMaterial? physicsMaterial,
            StaticMeshGroupKey groupKey,
            Bounds bounds)
        {
            Block = block;
            Filter = filter;
            Renderer = renderer;
            Mesh = mesh;
            Material = material;
            PhysicsMaterial = physicsMaterial;
            GroupKey = groupKey;
            _vertexCount = mesh.vertexCount;
            _matrix = renderer.transform.localToWorldMatrix;
            _active = renderer.gameObject.activeInHierarchy;
            _enabled = renderer.enabled;
            _forceRenderingOff = renderer.forceRenderingOff;
            _lightmapScaleOffset = renderer.lightmapScaleOffset;
            _realtimeLightmapScaleOffset = renderer.realtimeLightmapScaleOffset;
            _boundsCenter = bounds.center;
            _boundsSize = bounds.size;
        }

        public BlockProperties Block { get; }
        public MeshFilter Filter { get; }
        public MeshRenderer Renderer { get; }
        public Mesh Mesh { get; }
        public Material Material { get; }
        public PhysicMaterial? PhysicsMaterial { get; }
        public StaticMeshGroupKey GroupKey { get; }

        public bool MatchesCurrent()
        {
            if (Renderer == null || Filter == null || Block == null || Mesh == null || Material == null ||
                Mesh.vertexCount != _vertexCount || !Mesh.isReadable || Mesh.subMeshCount != 1 ||
                Block.placeDynamic || Block.isEditor || Block.isStart || Block.isFinish || Block.isCheckpoint || Block.isPodium || Block.isFan ||
                Renderer.gameObject.layer != GroupKey.Layer || Renderer.gameObject.tag != GroupKey.Tag ||
                !RenderKey(Block, Renderer).Equals(GroupKey.RenderState) ||
                Renderer.gameObject.activeInHierarchy != _active || Renderer.enabled != _enabled ||
                Renderer.forceRenderingOff != _forceRenderingOff || Filter.sharedMesh != Mesh ||
                Renderer.sharedMaterials.Length != 1 || Renderer.sharedMaterial != Material ||
                Renderer.HasPropertyBlock() || Renderer.lightmapScaleOffset != _lightmapScaleOffset ||
                Renderer.realtimeLightmapScaleOffset != _realtimeLightmapScaleOffset ||
                Renderer.bounds.center != _boundsCenter || Renderer.bounds.size != _boundsSize)
            {
                return false;
            }
            Matrix4x4 current = Renderer.transform.localToWorldMatrix;
            for (int index = 0; index < 16; index++)
            {
                if (current[index] != _matrix[index])
                    return false;
            }
            return true;
        }
    }

    private sealed class GroupEntry
    {
        public GroupEntry(StaticMeshGroupKey key, List<SourceEntry> sources, PreparedMeshGroup? prepared = null)
        {
            Key = key;
            Sources = sources;
            Prepared = prepared;
        }

        public StaticMeshGroupKey Key { get; }
        public List<SourceEntry> Sources { get; }
        public PreparedMeshGroup? Prepared { get; }
    }

    private readonly struct PartitionWork
    {
        public PartitionWork(GroupEntry group, StaticMeshPartition partition)
        {
            Group = group;
            Partition = partition;
        }

        public GroupEntry Group { get; }
        public StaticMeshPartition Partition { get; }
    }

    private sealed class OwnedOutput
    {
        public OwnedOutput(
            GameObject root,
            Mesh mesh,
            MeshRenderer renderer,
            CustomLOD lod,
            List<SourceEntry> sources)
        {
            Root = root;
            Mesh = mesh;
            Renderer = renderer;
            Lod = lod;
            Sources = sources;
        }

        public GameObject Root { get; }
        public Mesh Mesh { get; }
        public MeshRenderer Renderer { get; }
        public CustomLOD Lod { get; }
        public List<SourceEntry> Sources { get; }
    }

    private readonly struct SourceRendererState
    {
        public SourceRendererState(MeshRenderer renderer, bool enabled)
        {
            Renderer = renderer;
            Enabled = enabled;
        }

        public MeshRenderer Renderer { get; }
        public bool Enabled { get; }
    }
}

internal sealed class StaticMeshCombineOwned : MonoBehaviour
{
}

internal static class StaticMeshCombinePatches
{
    public static bool EndStartPrefix(SetupGame __instance)
        => StaticMeshCombineRuntime.InterceptEndStart(__instance);

    public static bool NativeBatchingPrefix()
        => !StaticMeshCombineRuntime.ShouldSuppressNative();
}
