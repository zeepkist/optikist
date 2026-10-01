using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class DynamicOcclusionRuntime
{
    private const int CameraCapacity = 4;
    private const int BufferSlotCount = 3;
    private const int DiscoveryBudgetMs = 2;
    private const float CameraCutDistanceSquared = 16f;
    private const float CameraCutAngle = 15f;
    private const float PendingResultDistanceSquared = 0.25f;
    private const float PendingResultAngle = 3f;

    [StructLayout(LayoutKind.Sequential)]
    private struct GpuCandidate
    {
        public const int Stride = 32;
        public Vector4 Center;
        public Vector4 Extents;
    }

    private sealed class CameraVote
    {
        public DynamicOcclusionObservation Observation;
        public bool Relevant;
        public int LastQueryFrame = int.MinValue;
        public int AcceptedSequence;
    }

    private sealed class Candidate
    {
        public int Id;
        public MeshRenderer Renderer = null!;
        public MeshFilter Filter = null!;
        public readonly CameraVote[] Votes =
        {
            new CameraVote(), new CameraVote(), new CameraVote(), new CameraVote(),
        };
        public Bounds Bounds;
        public Matrix4x4 Matrix;
        public int MeshId;
        public int MaterialHash;
        public int Layer;
        public bool Active;
        public bool Enabled;
        public bool HasPropertyBlock;
        public bool ExternallyForcedOff;
        public ShadowCastingMode ShadowMode;
        public bool Eligible;
        public bool Suppressed;
    }

    private readonly struct QueryWork
    {
        public QueryWork(Candidate candidate, int lastQueryFrame, bool starved)
        {
            Candidate = candidate;
            LastQueryFrame = lastQueryFrame;
            Starved = starved;
        }

        public Candidate Candidate { get; }
        public int LastQueryFrame { get; }
        public bool Starved { get; }
    }

    private sealed class QueryWorkComparer : IComparer<QueryWork>
    {
        public static readonly QueryWorkComparer Instance = new QueryWorkComparer();

        public int Compare(QueryWork left, QueryWork right)
        {
            int result = right.Starved.CompareTo(left.Starved);
            if (result != 0)
                return result;
            result = right.Candidate.Suppressed.CompareTo(left.Candidate.Suppressed);
            if (result != 0)
                return result;
            result = left.LastQueryFrame.CompareTo(right.LastQueryFrame);
            return result != 0 ? result : left.Candidate.Id.CompareTo(right.Candidate.Id);
        }
    }

    private sealed class QuerySlot : IDisposable
    {
        private readonly CameraState _owner;
        public readonly ComputeBuffer Input;
        public readonly ComputeBuffer Output;
        public readonly GpuCandidate[] InputData;
        public readonly int[] CandidateIds;
        public readonly Vector3[] BoundsCenters;
        public readonly Vector3[] BoundsExtents;
        public readonly Action<AsyncGPUReadbackRequest> Callback;
        public bool Pending;
        public int Count;
        public int Generation;
        public int Sequence;
        public int Width;
        public int Height;
        public float FieldOfView;
        public float NearClip;
        public float FarClip;
        public int CullingMask;
        public Vector3 CameraPosition;
        public Quaternion CameraRotation;

        public QuerySlot(CameraState owner, int capacity)
        {
            _owner = owner;
            Input = null!;
            Output = null!;
            try
            {
                Input = new ComputeBuffer(capacity, GpuCandidate.Stride, ComputeBufferType.Structured);
                Output = new ComputeBuffer(capacity, sizeof(uint), ComputeBufferType.Structured);
            }
            catch
            {
                Input?.Dispose();
                Output?.Dispose();
                throw;
            }
            InputData = new GpuCandidate[capacity];
            CandidateIds = new int[capacity];
            BoundsCenters = new Vector3[capacity];
            BoundsExtents = new Vector3[capacity];
            Callback = Complete;
        }

        private void Complete(AsyncGPUReadbackRequest request)
            => DynamicOcclusionRuntime.CompleteReadback(_owner, this, request);

        public void Dispose()
        {
            Input.Dispose();
            Output.Dispose();
        }
    }

    private sealed class CameraState
    {
        public readonly Camera Camera;
        public readonly int Index;
        public readonly CommandBuffer Command;
        public readonly QuerySlot[] Slots;
        public readonly Plane[] FrustumPlanes = new Plane[6];
        public RenderTexture DepthPyramid;
        public DepthTextureMode OriginalDepthMode;
        public bool AddedDepthBit;
        public bool CommandScheduled;
        public bool Disposed;
        public bool BuffersDisposed;
        public int NextSlot;
        public int LastQueryFrame = int.MinValue;
        public int LastWidth;
        public int LastHeight;
        public float LastFieldOfView;
        public float LastNear;
        public float LastFar;
        public int LastCullingMask;
        public Vector3 LastPosition;
        public Quaternion LastRotation;
        public bool HasCameraPose;

        public CameraState(Camera camera, int index, int resolution, int capacity)
        {
            Camera = camera;
            Index = index;
            OriginalDepthMode = camera.depthTextureMode;
            AddedDepthBit = (camera.depthTextureMode & DepthTextureMode.Depth) == 0;
            Command = new CommandBuffer { name = $"ZeepCentraal Occlusion Camera {index + 1}" };
            DepthPyramid = null!;
            Slots = Array.Empty<QuerySlot>();
            var createdSlots = new List<QuerySlot>(BufferSlotCount);
            try
            {
                DepthPyramid = CreateDepthPyramid(resolution, index);
                for (int slotIndex = 0; slotIndex < BufferSlotCount; slotIndex++)
                    createdSlots.Add(new QuerySlot(this, capacity));
                Slots = createdSlots.ToArray();
                camera.depthTextureMode |= DepthTextureMode.Depth;
                camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, Command);
            }
            catch
            {
                for (int slotIndex = 0; slotIndex < createdSlots.Count; slotIndex++)
                    createdSlots[slotIndex].Dispose();
                if (DepthPyramid != null)
                {
                    DepthPyramid.Release();
                    UnityEngine.Object.Destroy(DepthPyramid);
                }
                Command.Release();
                if (AddedDepthBit && camera != null)
                    camera.depthTextureMode &= ~DepthTextureMode.Depth;
                throw;
            }
        }

        public QuerySlot? AcquireSlot()
        {
            for (int offset = 0; offset < BufferSlotCount; offset++)
            {
                int index = (NextSlot + offset) % BufferSlotCount;
                QuerySlot slot = Slots[index];
                if (slot.Pending)
                    continue;
                NextSlot = (index + 1) % BufferSlotCount;
                return slot;
            }
            return null;
        }

        public void Detach()
        {
            if (Disposed)
                return;
            Disposed = true;
            Command.Clear();
            if (Camera != null)
            {
                Camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, Command);
                if (AddedDepthBit)
                    Camera.depthTextureMode &= ~DepthTextureMode.Depth;
            }
            Command.Release();
            if (DepthPyramid != null)
            {
                DepthPyramid.Release();
                UnityEngine.Object.Destroy(DepthPyramid);
            }
            TryDisposeBuffers();
        }

        public void TryDisposeBuffers()
        {
            if (!Disposed || BuffersDisposed)
                return;
            for (int index = 0; index < Slots.Length; index++)
            {
                if (Slots[index].Pending)
                    return;
            }
            for (int index = 0; index < Slots.Length; index++)
                Slots[index].Dispose();
            BuffersDisposed = true;
        }
    }

    private readonly struct AppliedRendererState
    {
        public AppliedRendererState(MeshRenderer renderer, ShadowCastingMode shadowMode, bool forceRenderingOff)
        {
            Renderer = renderer;
            ShadowMode = shadowMode;
            ForceRenderingOff = forceRenderingOff;
        }

        public MeshRenderer Renderer { get; }
        public ShadowCastingMode ShadowMode { get; }
        public bool ForceRenderingOff { get; }
    }

    private static readonly List<Candidate> Candidates = new List<Candidate>(4096);
    private static readonly Dictionary<int, Candidate> CandidatesById = new Dictionary<int, Candidate>();
    private static readonly HashSet<int> DiscoveryIds = new HashSet<int>();
    private static readonly List<MeshRenderer> DiscoveryRenderers = new List<MeshRenderer>(4096);
    private static readonly List<Material> MaterialScratch = new List<Material>(8);
    private static readonly Dictionary<int, bool> MaterialTagEligibility = new Dictionary<int, bool>();
    private static readonly List<QueryWork> QueryWorkItems = new List<QueryWork>(4096);
    private static readonly Camera?[] ActiveCameras = new Camera?[CameraCapacity];
    private static readonly CameraState?[] CameraStates = new CameraState?[CameraCapacity];
    private static readonly List<CameraState> RetiredCameraStates = new List<CameraState>();
    private static readonly List<AppliedRendererState> AppliedStates = new List<AppliedRendererState>(2048);
    private static readonly Camera?[] RenderScopeCameras = new Camera?[8];
    private static readonly bool[] RenderScopeManaged = new bool[8];

    private static ManualLogSource? _logger;
    private static DynamicOcclusionAssets? _assets;
    private static bool _initialized;
    private static bool _moduleValidated;
    private static bool _moduleFaulted;
    private static bool _runReady;
    private static bool _bundleWarningLogged;
    private static bool _capabilityWarningLogged;
    private static int _generation = 1;
    private static int _sequence;
    private static int _activeCameraCount;
    private static int _discoveryIndex;
    private static int _discoverySceneHandle = int.MinValue;
    private static bool _discoveryRequested;
    private static int _renderScopeDepth;

    private static readonly int SourceDepthId = Shader.PropertyToID("_CameraDepthTexture");
    private static readonly int PyramidWriteId = Shader.PropertyToID("_OcclusionDepthOutput");
    private static readonly int PyramidReadId = Shader.PropertyToID("_OcclusionDepthInput");
    private static readonly int PyramidTextureId = Shader.PropertyToID("_OcclusionDepthPyramid");
    private static readonly int InputBufferId = Shader.PropertyToID("_OcclusionCandidates");
    private static readonly int OutputBufferId = Shader.PropertyToID("_OcclusionResults");
    private static readonly int SourceSizeId = Shader.PropertyToID("_OcclusionSourceSize");
    private static readonly int SourceMipSizeId = Shader.PropertyToID("_OcclusionSourceMipSize");
    private static readonly int TargetSizeId = Shader.PropertyToID("_OcclusionTargetSize");
    private static readonly int CandidateCountId = Shader.PropertyToID("_OcclusionCandidateCount");
    private static readonly int MaximumMipId = Shader.PropertyToID("_OcclusionMaximumMip");
    private static readonly int ViewProjectionId = Shader.PropertyToID("_OcclusionViewProjection");
    private static readonly int WorldToCameraId = Shader.PropertyToID("_OcclusionWorldToCamera");
    private static readonly int ZBufferParamsId = Shader.PropertyToID("_OcclusionZBufferParams");
    private static readonly int NearFarId = Shader.PropertyToID("_OcclusionNearFar");
    private static readonly int CameraPositionId = Shader.PropertyToID("_OcclusionCameraPosition");

    public static void Initialize(ManualLogSource logger)
    {
        if (_initialized)
            return;
        _initialized = true;
        _logger = logger;
        Camera.onPreCull += OnCameraPreCull;
        Camera.onPostRender += OnCameraPostRender;
    }

    public static void ConfigureModule(bool validated)
        => _moduleValidated = validated;

    public static void Tick()
    {
        if (!_initialized)
            return;
        _runReady = false;
        if (_renderScopeDepth != 0 || AppliedStates.Count != 0)
        {
            RestoreAppliedSuppression();
            _renderScopeDepth = 0;
        }
        DisposeRetiredCameraStates();
        if (!ShouldRun())
        {
            Deactivate(false);
            return;
        }
        _runReady = true;
        if (!_discoveryRequested && !StaticMeshCombineRuntime.IsBuilding)
        {
            PlayerManager manager = PlayerManager.Instance;
            GameMaster master = manager == null ? null! : manager.currentMaster;
            if (master != null)
                BeginDiscovery(master);
        }
        ContinueDiscovery();
    }

    public static void LateTick()
    {
        if (!_runReady || _assets == null || _discoveryIndex < DiscoveryRenderers.Count)
            return;
        try
        {
            if (!EnsureCameras())
                return;
            UpdateCandidatesAndVotes();
            for (int index = 0; index < _activeCameraCount; index++)
                ScheduleQuery(CameraStates[index]!);
        }
        catch (Exception exception)
        {
            Fault(exception);
        }
    }

    public static void LevelReady(SetupGame setup)
    {
        if (setup == null || StaticMeshCombineRuntime.IsBuilding || !ShouldRun())
            return;
        GameMaster master = setup.GetComponent<GameMaster>();
        if (master == null && PlayerManager.Instance != null)
            master = PlayerManager.Instance.currentMaster;
        if (master != null)
            BeginDiscovery(master);
    }

    public static void InvalidateCandidates()
    {
        RevealAll();
        Candidates.Clear();
        CandidatesById.Clear();
        DiscoveryRenderers.Clear();
        DiscoveryIds.Clear();
        MaterialTagEligibility.Clear();
        _discoveryIndex = 0;
        _discoveryRequested = false;
        _generation++;
    }

    public static void OnOptionsChanged()
    {
        _moduleFaulted = false;
        _runReady = false;
        _bundleWarningLogged = false;
        _capabilityWarningLogged = false;
        InvalidateCandidates();
        Deactivate(true);
    }

    public static void SceneUnloaded(Scene scene)
    {
        _runReady = false;
        if (scene.handle == _discoverySceneHandle)
            InvalidateCandidates();
        Deactivate(false);
    }

    public static void Shutdown()
    {
        if (!_initialized)
            return;
        Camera.onPreCull -= OnCameraPreCull;
        Camera.onPostRender -= OnCameraPostRender;
        InvalidateCandidates();
        Deactivate(true);
        for (int index = 0; index < RetiredCameraStates.Count; index++)
            RetiredCameraStates[index].TryDisposeBuffers();
        RetiredCameraStates.Clear();
        _assets?.Dispose();
        _assets = null;
        MaterialTagEligibility.Clear();
        _initialized = false;
        _moduleValidated = false;
        _moduleFaulted = false;
        _runReady = false;
        _logger = null;
    }

    private static bool ShouldRun()
    {
        if (!_moduleValidated || _moduleFaulted || !PerformanceRuntime.Active ||
            !PerformanceRuntime.Options.EnableDynamicOcclusionCulling)
            return false;
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(scene.name, "GameScene", StringComparison.Ordinal))
            return false;
        if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback ||
            !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
            !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RFloat))
        {
            if (!_capabilityWarningLogged)
            {
                _capabilityWarningLogged = true;
                _logger?.LogWarning("Dynamic occlusion disabled: compute shaders, async GPU readback, or random-write RFloat textures are unsupported.");
            }
            return false;
        }
        if (_assets == null)
        {
            try
            {
                _assets = DynamicOcclusionAssets.Load();
                _logger?.LogInfo("Occlusion AssetBundle loaded; CopyDepth, ReduceMaxDepth and TestBounds kernels ready.");
            }
            catch (Exception exception)
            {
                _moduleFaulted = true;
                if (!_bundleWarningLogged)
                {
                    _bundleWarningLogged = true;
                    _logger?.LogWarning($"Dynamic occlusion disabled: {exception.GetBaseException().Message}");
                }
                return false;
            }
        }
        return true;
    }

    private static void BeginDiscovery(GameMaster master)
    {
        InvalidateCandidates();
        _discoveryRequested = true;
        _discoverySceneHandle = master.gameObject.scene.handle;
        if (master.allBlockPropertiesInThisLevel != null)
        {
            for (int blockIndex = 0; blockIndex < master.allBlockPropertiesInThisLevel.Count; blockIndex++)
            {
                BlockProperties block = master.allBlockPropertiesInThisLevel[blockIndex];
                if (block == null)
                    continue;
                MeshRenderer[] renderers = block.GetComponentsInChildren<MeshRenderer>(true);
                for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
                    AddDiscoveryRenderer(renderers[rendererIndex]);
            }
        }
        StaticMeshCombineOwned[] combined = Resources.FindObjectsOfTypeAll<StaticMeshCombineOwned>();
        for (int index = 0; index < combined.Length; index++)
        {
            if (combined[index] == null || combined[index].gameObject.scene.handle != _discoverySceneHandle)
                continue;
            MeshRenderer renderer = combined[index].GetComponent<MeshRenderer>();
            if (renderer != null)
                AddDiscoveryRenderer(renderer);
        }
    }

    private static void AddDiscoveryRenderer(MeshRenderer renderer)
    {
        if (renderer == null || renderer.gameObject.scene.handle != _discoverySceneHandle)
            return;
        int id = renderer.GetInstanceID();
        if (DiscoveryIds.Add(id))
            DiscoveryRenderers.Add(renderer);
    }

    private static void ContinueDiscovery()
    {
        if (!_discoveryRequested || _discoveryIndex >= DiscoveryRenderers.Count)
            return;
        var timer = Stopwatch.StartNew();
        while (_discoveryIndex < DiscoveryRenderers.Count)
        {
            TryRegister(DiscoveryRenderers[_discoveryIndex++]);
            if (timer.ElapsedMilliseconds >= DiscoveryBudgetMs)
                return;
        }
        _logger?.LogInfo($"Dynamic occlusion discovered {Candidates.Count:N0} opaque/cutout level renderers.");
    }

    private static void TryRegister(MeshRenderer renderer)
    {
        if (renderer == null || renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
            renderer.shadowCastingMode == ShadowCastingMode.TwoSided || renderer.forceRenderingOff ||
            renderer.HasPropertyBlock())
            return;
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null || !MaterialsAreOpaqueOrCutout(renderer, out int materialHash))
            return;
        var candidate = new Candidate
        {
            Id = renderer.GetInstanceID(),
            Renderer = renderer,
            Filter = filter,
            Bounds = renderer.bounds,
            Matrix = renderer.transform.localToWorldMatrix,
            MeshId = filter.sharedMesh.GetInstanceID(),
            MaterialHash = materialHash,
            Layer = renderer.gameObject.layer,
            Active = renderer.gameObject.activeInHierarchy,
            Enabled = renderer.enabled,
            HasPropertyBlock = false,
            ExternallyForcedOff = false,
            ShadowMode = renderer.shadowCastingMode,
        };
        Candidates.Add(candidate);
        CandidatesById.Add(candidate.Id, candidate);
    }

    private static bool MaterialsAreOpaqueOrCutout(MeshRenderer renderer, out int hash)
    {
        hash = 17;
        MaterialScratch.Clear();
        renderer.GetSharedMaterials(MaterialScratch);
        if (MaterialScratch.Count == 0)
            return false;
        for (int index = 0; index < MaterialScratch.Count; index++)
        {
            Material material = MaterialScratch[index];
            if (material == null || !MaterialIsOpaqueOrCutout(material))
                return false;
            unchecked
            {
                hash = hash * 31 + material.GetInstanceID();
                hash = hash * 31 + material.renderQueue;
                hash = hash * 31 + (material.IsKeywordEnabled("_ALPHATEST_ON") ? 1 : 0);
                if (material.HasProperty("_Mode"))
                    hash = hash * 31 + Mathf.RoundToInt(material.GetFloat("_Mode"));
                if (material.HasProperty("_Surface"))
                    hash = hash * 31 + Mathf.RoundToInt(material.GetFloat("_Surface"));
            }
        }
        return true;
    }

    private static bool MaterialIsOpaqueOrCutout(Material material)
    {
        int materialId = material.GetInstanceID();
        if (!MaterialTagEligibility.TryGetValue(materialId, out bool tagEligible))
        {
            string renderType = material.GetTag("RenderType", false, string.Empty);
            tagEligible = renderType.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) < 0 ||
                          renderType.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;
            MaterialTagEligibility.Add(materialId, tagEligible);
        }
        return DynamicOcclusionMaterialPolicy.IsOpaqueOrCutout(
            new DynamicOcclusionMaterialEligibilityInput(
                tagEligible,
                material.renderQueue,
                material.HasProperty("_Surface") && material.GetFloat("_Surface") >= 0.5f,
                material.HasProperty("_Mode") ? material.GetFloat("_Mode") : 0f,
                material.IsKeywordEnabled("_ALPHABLEND_ON"),
                material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"),
                !material.HasProperty("_SrcBlend") ||
                    Mathf.RoundToInt(material.GetFloat("_SrcBlend")) == (int)BlendMode.One,
                !material.HasProperty("_DstBlend") ||
                    Mathf.RoundToInt(material.GetFloat("_DstBlend")) == (int)BlendMode.Zero));
    }

    private static bool EnsureCameras()
    {
        PlayerManager manager = PlayerManager.Instance;
        int count = 0;
        if (manager != null)
        {
            AddCamera(manager.cameraPlayer1, ref count);
            AddCamera(manager.cameraPlayer2, ref count);
            AddCamera(manager.cameraPlayer3, ref count);
            AddCamera(manager.cameraPlayer4, ref count);
        }
        bool changed = count != _activeCameraCount;
        if (!changed)
        {
            for (int index = 0; index < count; index++)
            {
                if (CameraStates[index] == null || CameraStates[index]!.Camera != ActiveCameras[index])
                {
                    changed = true;
                    break;
                }
            }
        }
        if (!changed)
            return count != 0;

        DisposeCameraStates();
        _activeCameraCount = count;
        _generation++;
        RevealAll();
        for (int index = 0; index < count; index++)
        {
            CameraStates[index] = new CameraState(
                ActiveCameras[index]!, index,
                PerformanceRuntime.Options.DynamicOcclusionDepthResolution,
                PerformanceRuntime.Options.DynamicOcclusionQueriesPerCamera);
        }
        return count != 0;
    }

    private static void AddCamera(Camera camera, ref int count)
    {
        if (camera == null || !camera.isActiveAndEnabled || camera.cullingMask == 0 ||
            camera.rect.width <= 0f || camera.rect.height <= 0f ||
            camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            return;
        for (int index = 0; index < count; index++)
        {
            if (ActiveCameras[index] == camera)
                return;
        }
        if (count < CameraCapacity)
            ActiveCameras[count++] = camera;
    }

    private static readonly NumericalJobs RelevanceJobs = new NumericalJobs();

    private static void UpdateCandidatesAndVotes()
    {
        int frame = Time.frameCount;
        for (int cameraIndex = 0; cameraIndex < _activeCameraCount; cameraIndex++)
        {
            CameraState state = CameraStates[cameraIndex]!;
            Camera camera = state.Camera;
            camera.depthTextureMode |= DepthTextureMode.Depth;
            bool configChanged = state.LastWidth != camera.pixelWidth || state.LastHeight != camera.pixelHeight ||
                                 Mathf.Abs(state.LastFieldOfView - camera.fieldOfView) > 0.01f ||
                                 Mathf.Abs(state.LastNear - camera.nearClipPlane) > 0.001f ||
                                 Mathf.Abs(state.LastFar - camera.farClipPlane) > 0.01f ||
                                 state.LastCullingMask != camera.cullingMask;
            bool cameraCut = state.HasCameraPose &&
                             ((camera.transform.position - state.LastPosition).sqrMagnitude > CameraCutDistanceSquared ||
                              Quaternion.Angle(camera.transform.rotation, state.LastRotation) > CameraCutAngle);
            if (configChanged || cameraCut)
                InvalidateCameraVotes(cameraIndex);
            state.LastWidth = camera.pixelWidth;
            state.LastHeight = camera.pixelHeight;
            state.LastFieldOfView = camera.fieldOfView;
            state.LastNear = camera.nearClipPlane;
            state.LastFar = camera.farClipPlane;
            state.LastCullingMask = camera.cullingMask;
            state.LastPosition = camera.transform.position;
            state.LastRotation = camera.transform.rotation;
            state.HasCameraPose = true;
            GeometryUtility.CalculateFrustumPlanes(camera, state.FrustumPlanes);
        }

        for (int index = Candidates.Count - 1; index >= 0; index--)
        {
            Candidate candidate = Candidates[index];
            if (candidate.Renderer == null || candidate.Filter == null)
            {
                Candidates.RemoveAt(index);
                CandidatesById.Remove(candidate.Id);
                continue;
            }
            UpdateCandidateState(candidate);
        }
        RelevanceJobs.Begin();
        bool prepared = NumericalJobs.Enabled && Candidates.Count >= JobBatchPolicy.NumericalThreshold;
        if (prepared)
        {
            for (int cameraIndex = 0; cameraIndex < _activeCameraCount; cameraIndex++)
            {
                CameraState state = CameraStates[cameraIndex]!;
                RelevanceJobs.Views.Add(NumericalJobs.Viewer(state.Camera.transform.position, state.Camera.cullingMask, state.FrustumPlanes));
            }
            float minimum = PerformanceRuntime.Options.DynamicOcclusionMinimumDistance;
            foreach (Candidate item in Candidates)
                RelevanceJobs.Inputs.Add(new NumericCandidate { Id = item.Id, Work = NumericWork.Occlusion,
                    Bounds = NumericalJobs.Bounds(item.Bounds), Mask = 1 << item.Layer, MinimumDistanceSquared = minimum * minimum });
            prepared = RelevanceJobs.Run();
        }
        for (int index = Candidates.Count - 1; index >= 0; index--)
        {
            Candidate candidate = Candidates[index];
            bool validSnapshot = prepared && RelevanceJobs.IsCurrent && RelevanceJobs.Results[index].Id == candidate.Id &&
                RelevanceJobs.Inputs[index].Bounds.Matches(NumericalJobs.Bounds(candidate.Renderer.bounds));
            bool uncertain = prepared && (!validSnapshot || RelevanceJobs.Results[index].Uncertain);
            bool anyRelevant = false;
            bool allConfirmed = candidate.Eligible;
            for (int cameraIndex = 0; cameraIndex < CameraCapacity; cameraIndex++)
            {
                CameraVote vote = candidate.Votes[cameraIndex];
                if (cameraIndex >= _activeCameraCount || !candidate.Eligible)
                {
                    vote.Relevant = false;
                    continue;
                }
                CameraState state = CameraStates[cameraIndex]!;
                Camera camera = state.Camera;
                uint bit = 1u << cameraIndex;
                bool relevant = validSnapshot ? (RelevanceJobs.Results[index].Relevant & bit) != 0 :
                    (camera.cullingMask & (1 << candidate.Layer)) != 0 && GeometryUtility.TestPlanesAABB(state.FrustumPlanes, candidate.Bounds);
                vote.Relevant = relevant;
                if (!relevant)
                    continue;
                anyRelevant = true;
                bool near = validSnapshot ? (RelevanceJobs.Results[index].Near & bit) != 0 :
                    candidate.Bounds.SqrDistance(camera.transform.position) < PerformanceRuntime.Options.DynamicOcclusionMinimumDistance *
                    PerformanceRuntime.Options.DynamicOcclusionMinimumDistance;
                if (near || uncertain)
                {
                    vote.Observation = DynamicOcclusionPolicy.ApplyResult(
                        vote.Observation, DynamicOcclusionResult.Visible, frame, _generation);
                }
                if (!DynamicOcclusionPolicy.IsConfirmedOccluded(
                        vote.Observation, frame, _generation,
                        PerformanceRuntime.Options.DynamicOcclusionQueryIntervalFrames))
                {
                    allConfirmed = false;
                }
            }
            candidate.Suppressed = !uncertain && anyRelevant && allConfirmed;
        }
    }

    private static void UpdateCandidateState(Candidate candidate)
    {
        MeshRenderer renderer = candidate.Renderer;
        Mesh mesh = candidate.Filter.sharedMesh;
        bool materialsEligible = MaterialsAreOpaqueOrCutout(renderer, out int materialHash);
        Bounds bounds = renderer.bounds;
        Matrix4x4 matrix = renderer.transform.localToWorldMatrix;
        bool active = renderer.gameObject.activeInHierarchy;
        bool enabled = renderer.enabled;
        bool propertyBlock = renderer.HasPropertyBlock();
        bool forceOff = renderer.forceRenderingOff;
        ShadowCastingMode shadowMode = renderer.shadowCastingMode;
        int meshId = mesh == null ? 0 : mesh.GetInstanceID();
        int layer = renderer.gameObject.layer;
        bool changed = candidate.Bounds.center != bounds.center || candidate.Bounds.extents != bounds.extents ||
                       !MatrixMatches(candidate.Matrix, matrix) || candidate.Active != active ||
                       candidate.Enabled != enabled || candidate.HasPropertyBlock != propertyBlock ||
                       candidate.ExternallyForcedOff != forceOff || candidate.ShadowMode != shadowMode ||
                       candidate.MeshId != meshId || candidate.MaterialHash != materialHash || candidate.Layer != layer;
        candidate.Bounds = bounds;
        candidate.Matrix = matrix;
        candidate.Active = active;
        candidate.Enabled = enabled;
        candidate.HasPropertyBlock = propertyBlock;
        candidate.ExternallyForcedOff = forceOff;
        candidate.ShadowMode = shadowMode;
        candidate.MeshId = meshId;
        candidate.MaterialHash = materialHash;
        candidate.Layer = layer;
        candidate.Eligible = DynamicOcclusionEligibility.IsEligible(new DynamicOcclusionRendererEligibilityInput(
            true, active, enabled, mesh != null, materialsEligible, materialsEligible,
            propertyBlock, forceOff, (int)shadowMode));
        if (changed)
            ResetCandidate(candidate);
    }

    private static bool MatrixMatches(Matrix4x4 left, Matrix4x4 right)
    {
        for (int index = 0; index < 16; index++)
        {
            if (Mathf.Abs(left[index] - right[index]) > 0.0001f)
                return false;
        }
        return true;
    }

    private static void ResetCandidate(Candidate candidate)
    {
        candidate.Suppressed = false;
        for (int index = 0; index < CameraCapacity; index++)
        {
            candidate.Votes[index].Observation = default;
            candidate.Votes[index].AcceptedSequence = 0;
        }
    }

    private static void InvalidateCameraVotes(int cameraIndex)
    {
        for (int index = 0; index < Candidates.Count; index++)
        {
            Candidates[index].Suppressed = false;
            Candidates[index].Votes[cameraIndex].Observation = default;
            Candidates[index].Votes[cameraIndex].AcceptedSequence = 0;
        }
    }

    private static void ScheduleQuery(CameraState state)
    {
        int frame = Time.frameCount;
        int interval = PerformanceRuntime.Options.DynamicOcclusionQueryIntervalFrames;
        if (state.CommandScheduled || frame - state.LastQueryFrame < interval)
            return;
        QuerySlot? slot = state.AcquireSlot();
        if (slot == null)
            return;

        QueryWorkItems.Clear();
        float minimumDistance = PerformanceRuntime.Options.DynamicOcclusionMinimumDistance;
        float minimumDistanceSquared = minimumDistance * minimumDistance;
        Vector3 cameraPosition = state.Camera.transform.position;
        for (int index = 0; index < Candidates.Count; index++)
        {
            Candidate candidate = Candidates[index];
            CameraVote vote = candidate.Votes[state.Index];
            if (candidate.Eligible && vote.Relevant &&
                candidate.Bounds.SqrDistance(cameraPosition) >= minimumDistanceSquared)
            {
                bool starved = vote.LastQueryFrame == int.MinValue || frame - vote.LastQueryFrame >
                               DynamicOcclusionPolicy.MaximumResultAge(interval);
                QueryWorkItems.Add(new QueryWork(candidate, vote.LastQueryFrame, starved));
            }
        }
        QueryWorkItems.Sort(QueryWorkComparer.Instance);
        int count = Math.Min(QueryWorkItems.Count, PerformanceRuntime.Options.DynamicOcclusionQueriesPerCamera);
        for (int index = 0; index < count; index++)
        {
            Candidate candidate = QueryWorkItems[index].Candidate;
            Bounds bounds = candidate.Bounds;
            slot.InputData[index].Center = new Vector4(bounds.center.x, bounds.center.y, bounds.center.z, 1f);
            slot.InputData[index].Extents = new Vector4(bounds.extents.x, bounds.extents.y, bounds.extents.z, 0f);
            slot.CandidateIds[index] = candidate.Id;
            slot.BoundsCenters[index] = bounds.center;
            slot.BoundsExtents[index] = bounds.extents;
            candidate.Votes[state.Index].LastQueryFrame = frame;
        }
        if (count == 0)
            return;

        slot.Input.SetData(slot.InputData, 0, 0, count);
        slot.Pending = true;
        slot.Count = count;
        slot.Generation = _generation;
        slot.Sequence = ++_sequence;
        slot.Width = state.Camera.pixelWidth;
        slot.Height = state.Camera.pixelHeight;
        slot.FieldOfView = state.Camera.fieldOfView;
        slot.NearClip = state.Camera.nearClipPlane;
        slot.FarClip = state.Camera.farClipPlane;
        slot.CullingMask = state.Camera.cullingMask;
        slot.CameraPosition = state.Camera.transform.position;
        slot.CameraRotation = state.Camera.transform.rotation;
        state.LastQueryFrame = frame;
        RecordQueryCommands(state, slot);
        state.CommandScheduled = true;
    }

    private static void RecordQueryCommands(CameraState state, QuerySlot slot)
    {
        ComputeShader shader = _assets!.Shader;
        CommandBuffer command = state.Command;
        command.Clear();
        int resolution = PerformanceRuntime.Options.DynamicOcclusionDepthResolution;
        int groups = Mathf.CeilToInt(resolution / 8f);
        command.BeginSample("ZeepCentraal Occlusion Hi-Z");
        command.SetComputeVectorParam(shader, SourceSizeId,
            new Vector4(state.Camera.pixelWidth, state.Camera.pixelHeight,
                1f / Math.Max(1, state.Camera.pixelWidth), 1f / Math.Max(1, state.Camera.pixelHeight)));
        command.SetComputeIntParam(shader, TargetSizeId, resolution);
        command.SetComputeTextureParam(shader, _assets.CopyDepthKernel, SourceDepthId,
            new RenderTargetIdentifier("_CameraDepthTexture"));
        command.SetComputeTextureParam(shader, _assets.CopyDepthKernel, PyramidWriteId, state.DepthPyramid, 0);
        command.SetComputeVectorParam(shader, ZBufferParamsId, BuildZBufferParams(state.Camera));
        command.SetComputeVectorParam(shader, NearFarId,
            new Vector4(state.Camera.nearClipPlane, state.Camera.farClipPlane, 0f, 0f));
        command.DispatchCompute(shader, _assets.CopyDepthKernel, groups, groups, 1);

        int sourceSize = resolution;
        int maximumMip = 0;
        while (sourceSize > 1)
        {
            int targetSize = Math.Max(1, sourceSize >> 1);
            int targetGroups = Mathf.CeilToInt(targetSize / 8f);
            command.SetComputeIntParam(shader, SourceMipSizeId, sourceSize);
            command.SetComputeIntParam(shader, TargetSizeId, targetSize);
            command.SetComputeTextureParam(shader, _assets.ReduceKernel, PyramidReadId, state.DepthPyramid, maximumMip);
            command.SetComputeTextureParam(shader, _assets.ReduceKernel, PyramidWriteId, state.DepthPyramid, maximumMip + 1);
            command.DispatchCompute(shader, _assets.ReduceKernel, targetGroups, targetGroups, 1);
            sourceSize = targetSize;
            maximumMip++;
        }

        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(state.Camera.projectionMatrix, true);
        command.SetComputeMatrixParam(shader, ViewProjectionId, gpuProjection * state.Camera.worldToCameraMatrix);
        command.SetComputeMatrixParam(shader, WorldToCameraId, state.Camera.worldToCameraMatrix);
        command.SetComputeVectorParam(shader, CameraPositionId, state.Camera.transform.position);
        command.SetComputeIntParam(shader, CandidateCountId, slot.Count);
        command.SetComputeIntParam(shader, TargetSizeId, resolution);
        command.SetComputeIntParam(shader, MaximumMipId, maximumMip);
        command.SetComputeBufferParam(shader, _assets.TestKernel, InputBufferId, slot.Input);
        command.SetComputeBufferParam(shader, _assets.TestKernel, OutputBufferId, slot.Output);
        command.SetComputeTextureParam(shader, _assets.TestKernel, PyramidTextureId, state.DepthPyramid);
        command.DispatchCompute(shader, _assets.TestKernel, Mathf.CeilToInt(slot.Count / 64f), 1, 1);
        command.RequestAsyncReadback(slot.Output, slot.Callback);
        command.EndSample("ZeepCentraal Occlusion Hi-Z");
    }

    private static Vector4 BuildZBufferParams(Camera camera)
    {
        float near = camera.nearClipPlane;
        float far = camera.farClipPlane;
        if (SystemInfo.usesReversedZBuffer)
        {
            float x = -1f + far / near;
            return new Vector4(x, 1f, x / far, 1f / far);
        }
        float normalX = 1f - far / near;
        float normalY = far / near;
        return new Vector4(normalX, normalY, normalX / far, normalY / far);
    }

    private static void CompleteReadback(CameraState state, QuerySlot slot, AsyncGPUReadbackRequest request)
    {
        try
        {
            if (state.Disposed || request.hasError || slot.Generation != _generation || state.Camera == null ||
                !DynamicOcclusionPolicy.IsCameraConfigurationMatch(
                    slot.Width, slot.Height, state.Camera.pixelWidth, state.Camera.pixelHeight,
                    slot.FieldOfView, state.Camera.fieldOfView) ||
                Mathf.Abs(slot.NearClip - state.Camera.nearClipPlane) > 0.001f ||
                Mathf.Abs(slot.FarClip - state.Camera.farClipPlane) > 0.01f ||
                slot.CullingMask != state.Camera.cullingMask ||
                (state.Camera.transform.position - slot.CameraPosition).sqrMagnitude > PendingResultDistanceSquared ||
                Quaternion.Angle(state.Camera.transform.rotation, slot.CameraRotation) > PendingResultAngle)
            {
                RevealSlotCandidates(state, slot);
                return;
            }

            var data = request.GetData<uint>();
            int frame = Time.frameCount;
            for (int index = 0; index < slot.Count && index < data.Length; index++)
            {
                if (!CandidatesById.TryGetValue(slot.CandidateIds[index], out Candidate candidate) ||
                    candidate.Renderer == null || candidate.Bounds.center != slot.BoundsCenters[index] ||
                    candidate.Bounds.extents != slot.BoundsExtents[index])
                    continue;
                CameraVote vote = candidate.Votes[state.Index];
                if (slot.Sequence <= vote.AcceptedSequence)
                    continue;
                vote.AcceptedSequence = slot.Sequence;
                DynamicOcclusionResult result = data[index] == 3u
                    ? DynamicOcclusionResult.Occluded
                    : data[index] == 2u
                        ? DynamicOcclusionResult.Visible
                        : DynamicOcclusionResult.OutsideFrustum;
                vote.Observation = DynamicOcclusionPolicy.ApplyResult(vote.Observation, result, frame, _generation);
                if (result != DynamicOcclusionResult.Occluded)
                    candidate.Suppressed = false;
            }
        }
        catch (Exception exception)
        {
            Fault(exception);
        }
        finally
        {
            slot.Pending = false;
            slot.Count = 0;
            state.TryDisposeBuffers();
        }
    }

    private static void RevealSlotCandidates(CameraState state, QuerySlot slot)
    {
        for (int index = 0; index < slot.Count; index++)
        {
            if (!CandidatesById.TryGetValue(slot.CandidateIds[index], out Candidate candidate))
                continue;
            CameraVote vote = candidate.Votes[state.Index];
            if (slot.Sequence <= vote.AcceptedSequence)
                continue;
            vote.AcceptedSequence = slot.Sequence;
            vote.Observation = default;
            candidate.Suppressed = false;
        }
    }

    private static void OnCameraPreCull(Camera camera)
    {
        if (!_initialized)
            return;
        RestoreAppliedSuppression();
        if (_renderScopeDepth >= RenderScopeCameras.Length)
            _renderScopeDepth = 0;
        bool managed = IsManagedCamera(camera);
        RenderScopeCameras[_renderScopeDepth] = camera;
        RenderScopeManaged[_renderScopeDepth] = managed;
        _renderScopeDepth++;
        if (managed)
            ApplySuppression();
    }

    private static void OnCameraPostRender(Camera camera)
    {
        if (!_initialized)
            return;
        RestoreAppliedSuppression();
        for (int index = 0; index < _activeCameraCount; index++)
        {
            CameraState state = CameraStates[index]!;
            if (state.Camera == camera && state.CommandScheduled)
            {
                state.Command.Clear();
                state.CommandScheduled = false;
                break;
            }
        }
        if (_renderScopeDepth > 0)
            _renderScopeDepth--;
        if (_renderScopeDepth > 0 && RenderScopeManaged[_renderScopeDepth - 1])
            ApplySuppression();
    }

    private static bool IsManagedCamera(Camera camera)
    {
        if (!_runReady || camera == null)
            return false;
        for (int index = 0; index < _activeCameraCount; index++)
        {
            if (CameraStates[index]?.Camera == camera)
                return true;
        }
        return false;
    }

    private static void ApplySuppression()
    {
        for (int index = 0; index < Candidates.Count; index++)
        {
            Candidate candidate = Candidates[index];
            MeshRenderer renderer = candidate.Renderer;
            if (!candidate.Suppressed || renderer == null || !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff || renderer.HasPropertyBlock())
                continue;
            ShadowCastingMode mode = renderer.shadowCastingMode;
            DynamicOcclusionSuppressionKind suppression =
                DynamicOcclusionSuppressionPolicy.Select((int)mode);
            if (suppression == DynamicOcclusionSuppressionKind.None)
                continue;
            AppliedStates.Add(new AppliedRendererState(renderer, mode, renderer.forceRenderingOff));
            if (suppression == DynamicOcclusionSuppressionKind.ShadowsOnly)
                renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            else
                renderer.forceRenderingOff = true;
        }
    }

    private static void RestoreAppliedSuppression()
    {
        for (int index = AppliedStates.Count - 1; index >= 0; index--)
        {
            AppliedRendererState state = AppliedStates[index];
            if (state.Renderer == null)
                continue;
            if (DynamicOcclusionSuppressionPolicy.ShouldRestoreShadowMode(
                    (int)state.ShadowMode, (int)state.Renderer.shadowCastingMode))
                state.Renderer.shadowCastingMode = state.ShadowMode;
            if (state.ShadowMode == ShadowCastingMode.Off &&
                DynamicOcclusionSuppressionPolicy.ShouldRestoreForceRenderingOff(
                    state.ForceRenderingOff, state.Renderer.forceRenderingOff))
                state.Renderer.forceRenderingOff = state.ForceRenderingOff;
        }
        AppliedStates.Clear();
    }

    private static void RevealAll()
    {
        RestoreAppliedSuppression();
        for (int index = 0; index < Candidates.Count; index++)
            Candidates[index].Suppressed = false;
    }

    private static void Deactivate(bool disposeAssets)
    {
        RevealAll();
        DisposeCameraStates();
        _activeCameraCount = 0;
        for (int index = 0; index < ActiveCameras.Length; index++)
            ActiveCameras[index] = null;
        if (disposeAssets)
        {
            _assets?.Dispose();
            _assets = null;
        }
    }

    private static void DisposeCameraStates()
    {
        for (int index = 0; index < CameraStates.Length; index++)
        {
            CameraState? state = CameraStates[index];
            if (state == null)
                continue;
            state.Detach();
            if (!state.BuffersDisposed)
                RetiredCameraStates.Add(state);
            CameraStates[index] = null;
        }
    }

    private static void DisposeRetiredCameraStates()
    {
        for (int index = RetiredCameraStates.Count - 1; index >= 0; index--)
        {
            CameraState state = RetiredCameraStates[index];
            state.TryDisposeBuffers();
            if (state.BuffersDisposed)
                RetiredCameraStates.RemoveAt(index);
        }
    }

    private static void Fault(Exception exception)
    {
        if (_moduleFaulted)
            return;
        _moduleFaulted = true;
        _logger?.LogWarning($"Performance module 'dynamic occlusion' disabled: {exception.GetBaseException().Message}");
        Deactivate(false);
    }

    private static RenderTexture CreateDepthPyramid(int resolution, int cameraIndex)
    {
        var texture = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
        {
            name = $"[ZeepCentraal Occlusion] Hi-Z {cameraIndex + 1}",
            enableRandomWrite = true,
            useMipMap = true,
            autoGenerateMips = false,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (!texture.Create())
        {
            UnityEngine.Object.Destroy(texture);
            throw new InvalidOperationException("Could not create RFloat Hi-Z render texture.");
        }
        return texture;
    }
}

internal sealed class DynamicOcclusionAssets : IDisposable
{
    public const string BundleFileName = "ZeepCentraal.Optikist.occlusion";
    private AssetBundle? _bundle;

    public ComputeShader Shader { get; private set; } = null!;
    public int CopyDepthKernel { get; private set; }
    public int ReduceKernel { get; private set; }
    public int TestKernel { get; private set; }

    public static DynamicOcclusionAssets Load()
    {
        string? directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (string.IsNullOrEmpty(directory))
            throw new InvalidOperationException("Could not resolve performance plugin directory.");
        string path = Path.Combine(directory, BundleFileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"occlusion AssetBundle is missing: {path}", path);
        string bundleUnityVersion;
        using (FileStream stream = File.OpenRead(path))
            bundleUnityVersion = UnityAssetBundleHeader.ReadUnityVersion(stream);
        if (!UnityAssetBundleHeader.IsExactRuntimeMatch(bundleUnityVersion, Application.unityVersion))
        {
            throw new InvalidOperationException(
                $"occlusion AssetBundle targets Unity {bundleUnityVersion}, but Zeepkist runs " +
                $"Unity {Application.unityVersion}; rebuild it with the exact game runtime version.");
        }
        string identity = BundleFileIdentity.Describe(path);
        UnityEngine.Debug.Log($"Optikist loading AssetBundle: {identity}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");
        AssetBundle bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null)
            throw new InvalidOperationException($"Unity could not load occlusion AssetBundle: {identity}; Unity={Application.unityVersion}; GPU={SystemInfo.graphicsDeviceType}");
        try
        {
            ComputeShader[] shaders = bundle.LoadAllAssets<ComputeShader>();
            if (shaders.Length != 1 || shaders[0] == null)
                throw new InvalidOperationException("occlusion AssetBundle contains no unique compute shader.");
            var assets = new DynamicOcclusionAssets
            {
                _bundle = bundle,
                Shader = shaders[0],
            };
            assets.CopyDepthKernel = assets.Shader.FindKernel("CopyDepth");
            assets.ReduceKernel = assets.Shader.FindKernel("ReduceMaxDepth");
            assets.TestKernel = assets.Shader.FindKernel("TestBounds");
            return assets;
        }
        catch
        {
            bundle.Unload(true);
            throw;
        }
    }

    public void Dispose()
    {
        // Unity may destroy the native object before plugin OnDestroy runs.
        if (_bundle != null)
            _bundle.Unload(true);
        _bundle = null;
        Shader = null!;
    }
}

internal static class DynamicOcclusionPatches
{
    public static void EndStartPostfix(SetupGame __instance)
        => DynamicOcclusionRuntime.LevelReady(__instance);
}
