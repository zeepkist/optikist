using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrSceneGeometry : IDisposable
{
    private const string ProxyName = "[ZeepCentraal DXR Scene Proxy]";
    private const string BuildSampleName = "ZeepCentraal DXR Acceleration Structure Build";
    private const double FrameBudgetMilliseconds = 4d;
    private static readonly int GeometryKindId = Shader.PropertyToID("_GeometryKind");

    private readonly ManualLogSource _logger;
    private readonly Stopwatch _frameWatch = new Stopwatch();
    private readonly List<Candidate> _staticCandidates = new List<Candidate>(2048);
    private readonly List<Candidate> _dynamicCandidates = new List<Candidate>(512);
    private readonly List<Candidate> _racerCandidates = new List<Candidate>(512);
    private readonly List<Candidate> _selectedCandidates = new List<Candidate>(3072);
    private readonly List<ProxyEntry> _proxies = new List<ProxyEntry>(3072);
    private readonly List<Transform> _selectedRacerRoots = new List<Transform>(20);
    private readonly List<Transform> _primaryRacerRoots = new List<Transform>(2);
    private readonly List<Transform> _allRacerRoots = new List<Transform>(128);
    private readonly List<RacerRoot> _remoteRacers = new List<RacerRoot>(64);
    private readonly HashSet<int> _selectedDynamicIds = new HashSet<int>();
    private readonly Plane[] _frustumPlanes = new Plane[6];

    private DxrMaterialMapper? _materialMapper;
    private GameObject? _proxyRoot;
    private RayTracingAccelerationStructure? _accelerationStructure;
    private Renderer[]? _sources;
    private BuildStage _stage;
    private int _sourceIndex;
    private int _candidateIndex;
    private int _selectedStaticTriangles;
    private int _selectedDynamicTriangles;
    private int _selectedRacers;
    private DxrOptions? _options;
    private bool _warnedSkinnedFailure;
    private int _rejectedMaterials;
    private string _selectedSubject = "none";

    public DxrSceneGeometry(ManualLogSource logger) => _logger = logger;

    public bool IsBuilding => _stage != BuildStage.Idle && _stage != BuildStage.Ready && _stage != BuildStage.Faulted;
    public bool IsReady => _stage == BuildStage.Ready && _accelerationStructure != null;
    public bool HasGeometry => _proxies.Count != 0;
    public bool HasDynamicGeometry { get; private set; }
    public bool IsFaulted => _stage == BuildStage.Faulted;
    public Vector3 BuildCenter { get; private set; }
    public RayTracingAccelerationStructure? AccelerationStructure => IsReady ? _accelerationStructure : null;
    public IEnumerable<int> SelectedDynamicIds => _selectedDynamicIds;

    public void Begin(
        Vector3 center,
        Matrix4x4 cullingMatrix,
        DxrOptions options,
        Shader captureShader,
        IEnumerable<int>? retainedDynamicIds)
    {
        ReleaseRuntimeResources();
        BuildCenter = center;
        _options = options;
        _materialMapper = new DxrMaterialMapper(captureShader);
        GeometryUtility.CalculateFrustumPlanes(cullingMatrix, _frustumPlanes);
        if (retainedDynamicIds != null)
        {
            foreach (int instanceId in retainedDynamicIds)
                _selectedDynamicIds.Add(instanceId);
        }

        ResolveRacerRoots();
        _sources = Resources.FindObjectsOfTypeAll<Renderer>();
        _stage = BuildStage.Scanning;
    }

    public void Tick()
    {
        if (!IsBuilding)
            return;
        try
        {
            _frameWatch.Restart();
            while (_frameWatch.Elapsed.TotalMilliseconds < FrameBudgetMilliseconds)
            {
                switch (_stage)
                {
                    case BuildStage.Scanning:
                        if (!ScanNext())
                        {
                            SelectCandidates();
                            _stage = BuildStage.CreatingProxies;
                        }
                        break;
                    case BuildStage.CreatingProxies:
                        if (!CreateNextProxy())
                            _stage = BuildStage.BuildingAccelerationStructure;
                        break;
                    case BuildStage.BuildingAccelerationStructure:
                        BuildAccelerationStructure();
                        return;
                    default:
                        return;
                }
            }
        }
        catch (Exception exception)
        {
            _logger.LogError($"DXR geometry build failed: {exception}");
            ReleaseRuntimeResources();
            _stage = BuildStage.Faulted;
        }
    }

    public bool RefreshMaterials() => _materialMapper?.Refresh() == true;

    public void SynchronizeDynamicInstances()
    {
        if (!IsReady || _accelerationStructure == null)
            return;
        for (int index = 0; index < _proxies.Count; index++)
        {
            ProxyEntry entry = _proxies[index];
            if (entry.Proxy == null || entry.Failed)
                continue;
            if (entry.Source == null)
            {
                if (entry.LastMask != 0)
                {
                    _accelerationStructure.UpdateInstanceMask(entry.Proxy, 0);
                    entry.LastMask = 0;
                }
                continue;
            }

            bool childPathActive = !entry.PrimaryRacer ||
                IsChildPathActive(entry.Source.transform, entry.VisibilityRoot);
            bool active = DxrRacerVisibilityPolicy.IsVisible(
                entry.PrimaryRacer,
                entry.Source.enabled,
                entry.Source.forceRenderingOff,
                entry.Source.gameObject.activeInHierarchy,
                childPathActive);
            uint mask = DxrCameraFramePolicy.InstanceMask(active);
            if (mask != entry.LastMask)
            {
                _accelerationStructure.UpdateInstanceMask(entry.Proxy, mask);
                entry.LastMask = mask;
            }

            entry.PropertyBlock.Clear();
            entry.Source.GetPropertyBlock(entry.PropertyBlock);
            entry.PropertyBlock.SetFloat(GeometryKindId, (float)entry.Kind / 2f);
            entry.Proxy.SetPropertyBlock(entry.PropertyBlock);
            for (int submesh = 0; submesh < entry.SurfaceKinds.Length; submesh++)
            {
                entry.PropertyBlock.Clear();
                entry.Source.GetPropertyBlock(entry.PropertyBlock, submesh);
                if (entry.PropertyBlock.isEmpty)
                    entry.Proxy.SetPropertyBlock(null, submesh);
                else
                {
                    entry.PropertyBlock.SetFloat(GeometryKindId, (float)entry.Kind / 2f);
                    entry.Proxy.SetPropertyBlock(entry.PropertyBlock, submesh);
                }
            }
            if (entry.Kind == DxrGeometryKind.Static)
                continue;
            SynchronizeWorldTransform(entry.Source.transform, entry.Proxy.transform);

            if (entry.SourceMeshFilter != null && entry.ProxyMeshFilter != null &&
                entry.SourceMeshFilter.sharedMesh != entry.ProxyMeshFilter.sharedMesh)
            {
                entry.ProxyMeshFilter.sharedMesh = entry.SourceMeshFilter.sharedMesh;
            }
            try
            {
                if (entry.SourceSkinned != null && entry.ProxySkinned != null)
                    SynchronizeSkinned(entry.SourceSkinned, entry.ProxySkinned);
                _accelerationStructure.UpdateInstanceTransform(entry.Proxy);
            }
            catch (Exception exception) when (entry.SourceSkinned != null)
            {
                _accelerationStructure.UpdateInstanceMask(entry.Proxy, 0);
                entry.LastMask = 0;
                entry.Failed = true;
                if (!_warnedSkinnedFailure)
                {
                    _warnedSkinnedFailure = true;
                    _logger.LogWarning($"DXR skinned geometry disabled after Unity update failure: {exception.Message}");
                }
            }
        }
    }

    public void Dispose()
    {
        ReleaseRuntimeResources();
        _stage = BuildStage.Idle;
    }

    private bool ScanNext()
    {
        if (_sources == null || _sourceIndex >= _sources.Length)
            return false;
        Renderer source = _sources[_sourceIndex++];
        if (!TryCreateCandidate(source, out Candidate? candidate))
            return true;
        switch (candidate!.Kind)
        {
            case DxrGeometryKind.Static:
                _staticCandidates.Add(candidate);
                break;
            case DxrGeometryKind.Dynamic:
                _dynamicCandidates.Add(candidate);
                break;
            case DxrGeometryKind.Racer:
                _racerCandidates.Add(candidate);
                break;
        }
        return true;
    }

    private void SelectCandidates()
    {
        _staticCandidates.Sort(CompareStatic);
        _racerCandidates.Sort(CompareStatic);
        _dynamicCandidates.Sort(CompareDynamic);
        _selectedCandidates.Clear();

        int staticBudget = _options?.MaxTracedTriangles ?? 0;
        float radiusSquared = _options == null ? 0f : _options.GeometryRadius * _options.GeometryRadius;
        for (int index = 0; index < _staticCandidates.Count; index++)
        {
            Candidate candidate = _staticCandidates[index];
            if (candidate.DistanceSquared > radiusSquared)
                break;
            if (candidate.Triangles == 0 || candidate.Triangles > staticBudget - _selectedStaticTriangles)
                continue;
            _selectedCandidates.Add(candidate);
            _selectedStaticTriangles += candidate.Triangles;
        }

        if (_options?.IncludeRacerGeometry == true)
        {
            for (int index = 0; index < _racerCandidates.Count; index++)
                _selectedCandidates.Add(_racerCandidates[index]);
        }

        _selectedDynamicIds.Clear();
        if (_options?.IncludeDynamicObjects == true)
        {
            for (int index = 0;
                 index < _dynamicCandidates.Count && _selectedDynamicIds.Count < _options.MaxDynamicRenderers;
                 index++)
            {
                Candidate candidate = _dynamicCandidates[index];
                if (candidate.DistanceSquared > radiusSquared || candidate.Triangles == 0 ||
                    candidate.Triangles > _options.MaxDynamicTriangles - _selectedDynamicTriangles)
                {
                    continue;
                }
                _selectedCandidates.Add(candidate);
                _selectedDynamicIds.Add(candidate.Source.GetInstanceID());
                _selectedDynamicTriangles += candidate.Triangles;
            }
        }
    }

    private bool CreateNextProxy()
    {
        if (_candidateIndex >= _selectedCandidates.Count)
            return false;
        Candidate candidate = _selectedCandidates[_candidateIndex++];
        if (candidate.Source == null || candidate.Mesh == null || _materialMapper == null)
            return true;

        var proxyObject = new GameObject(ProxyName)
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = 0,
        };
        if (_proxyRoot == null)
        {
            _proxyRoot = new GameObject("[ZeepCentraal DXR Proxy Root]")
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = 0,
            };
        }
        proxyObject.transform.SetParent(_proxyRoot.transform, false);
        SynchronizeWorldTransform(candidate.Source.transform, proxyObject.transform);

        Renderer proxy;
        MeshFilter? sourceMeshFilter = candidate.Source.GetComponent<MeshFilter>();
        MeshFilter? proxyMeshFilter = null;
        SkinnedMeshRenderer? sourceSkinned = candidate.Source as SkinnedMeshRenderer;
        SkinnedMeshRenderer? proxySkinned = null;
        if (sourceSkinned != null)
        {
            proxySkinned = proxyObject.AddComponent<SkinnedMeshRenderer>();
            proxySkinned.sharedMesh = candidate.Mesh;
            proxySkinned.bones = sourceSkinned.bones;
            proxySkinned.rootBone = sourceSkinned.rootBone;
            proxySkinned.quality = sourceSkinned.quality;
            proxySkinned.localBounds = sourceSkinned.localBounds;
            proxySkinned.updateWhenOffscreen = true;
            proxySkinned.skinnedMotionVectors = false;
            proxySkinned.rayTracingMode = RayTracingMode.DynamicGeometry;
            proxy = proxySkinned;
        }
        else
        {
            proxyMeshFilter = proxyObject.AddComponent<MeshFilter>();
            proxyMeshFilter.sharedMesh = candidate.Mesh;
            var meshRenderer = proxyObject.AddComponent<MeshRenderer>();
            meshRenderer.rayTracingMode = candidate.Kind == DxrGeometryKind.Static
                ? RayTracingMode.Static
                : RayTracingMode.DynamicTransform;
            proxy = meshRenderer;
        }

        proxy.sharedMaterials = MapMaterials(candidate.Materials, candidate.Mesh.subMeshCount);
        proxy.shadowCastingMode = ShadowCastingMode.Off;
        proxy.receiveShadows = false;
        proxy.lightProbeUsage = LightProbeUsage.Off;
        proxy.reflectionProbeUsage = ReflectionProbeUsage.Off;
        proxy.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        proxy.allowOcclusionWhenDynamic = false;
        proxy.enabled = true;

        var propertyBlock = new MaterialPropertyBlock();
        candidate.Source.GetPropertyBlock(propertyBlock);
        propertyBlock.SetFloat(GeometryKindId, (float)candidate.Kind / 2f);
        proxy.SetPropertyBlock(propertyBlock);

        const uint mask = 0xffu;
        _proxies.Add(new ProxyEntry(
            candidate.Source, proxy, sourceMeshFilter, proxyMeshFilter, sourceSkinned, proxySkinned,
            candidate.Kind, candidate.PrimaryRacer, candidate.VisibilityRoot,
            mask, propertyBlock, candidate.SurfaceKinds));
        HasDynamicGeometry |= candidate.Kind != DxrGeometryKind.Static;
        return true;
    }

    private void BuildAccelerationStructure()
    {
        _sources = null;
        _accelerationStructure = new RayTracingAccelerationStructure();
        var stopwatch = Stopwatch.StartNew();
        for (int index = 0; index < _proxies.Count; index++)
        {
            ProxyEntry entry = _proxies[index];
            var flags = new RayTracingSubMeshFlags[entry.SurfaceKinds.Length];
            for (int subMesh = 0; subMesh < flags.Length; subMesh++)
            {
                DxrSurfaceKind surface = entry.SurfaceKinds[subMesh];
                flags[subMesh] = surface == DxrSurfaceKind.Opaque
                    ? RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly
                    : surface == DxrSurfaceKind.Cutout ? RayTracingSubMeshFlags.Enabled : 0;
            }
            _accelerationStructure.AddInstance(
                entry.Proxy, flags, true, false, entry.InstanceMask,
                unchecked((uint)entry.Source.GetInstanceID()));
        }

        Profiler.BeginSample(BuildSampleName);
        try
        {
            _accelerationStructure.Build();
        }
        finally
        {
            Profiler.EndSample();
        }
        stopwatch.Stop();
        _stage = BuildStage.Ready;
        if (_options?.DiagnosticLogging == true)
        {
            // GetSize can crash natively during Unity 2021.3 RTAS rebuilds.
            // Diagnostic logging must not query GPU allocation state here.
            _logger.LogInfo(
                $"DXR acceleration structure ready: {_proxies.Count} renderers " +
                $"({_selectedStaticTriangles:N0} static + {_selectedDynamicTriangles:N0} dynamic triangles, " +
                $"{_selectedRacers} racer roots), subject={_selectedSubject}, " +
                $"racer renderers={_racerCandidates.Count}, rejected materials={_rejectedMaterials}, " +
                $"active proxies={CountActiveProxies()}, " +
                $"center=({BuildCenter.x:F2}, {BuildCenter.y:F2}, {BuildCenter.z:F2}), " +
                $"{stopwatch.Elapsed.TotalMilliseconds:F1} ms build.");
        }
    }

    private bool TryCreateCandidate(Renderer source, out Candidate? candidate)
    {
        candidate = null;
        if (source == null || IsProxy(source) || source.GetComponentInParent<DisplayPlayerName>() != null)
            return false;
        Scene scene = source.gameObject.scene;
        bool selectedRacer = IsUnderAnyRoot(source.transform, _selectedRacerRoots);
        Transform? primaryRoot = FindContainingRoot(source.transform, _primaryRacerRoots);
        bool primaryRacer = primaryRoot != null;
        bool anyRacer = selectedRacer || IsUnderAnyRoot(source.transform, _allRacerRoots);
        bool childPathActive = !primaryRacer || IsChildPathActive(source.transform, primaryRoot);
        if (!DxrRacerVisibilityPolicy.IsVisible(
                primaryRacer,
                source.enabled,
                source.forceRenderingOff,
                source.gameObject.activeInHierarchy,
                childPathActive))
            return false;
        Mesh? mesh = source is SkinnedMeshRenderer skinned
            ? skinned.sharedMesh
            : source is MeshRenderer ? source.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (!scene.IsValid() || !scene.isLoaded || scene != SceneManager.GetActiveScene() ||
            mesh == null || mesh.subMeshCount == 0)
        {
            return false;
        }

        Material[] materials = CaptureMaterials(source, primaryRacer);
        if (materials.Length == 0)
            return false;
        DxrSurfaceKind[] surfaceKinds = ClassifySurfaces(materials, mesh.subMeshCount, primaryRacer);
        for (int surfaceIndex = 0; surfaceIndex < surfaceKinds.Length; surfaceIndex++)
        {
            if (surfaceKinds[surfaceIndex] == DxrSurfaceKind.Unsupported)
                _rejectedMaterials++;
        }
        int triangles = CountSupportedTriangles(mesh, surfaceKinds);
        if (triangles == 0)
            return false;

        DxrGeometryKind kind;
        if (selectedRacer)
            kind = DxrGeometryKind.Racer;
        else if (anyRacer)
            return false;
        else if (IsDynamic(source))
            kind = DxrGeometryKind.Dynamic;
        else if (source is MeshRenderer)
            kind = DxrGeometryKind.Static;
        else
            return false;

        float distanceSquared = source.bounds.SqrDistance(BuildCenter);
        bool retained = _selectedDynamicIds.Contains(source.GetInstanceID());
        bool visible = GeometryUtility.TestPlanesAABB(_frustumPlanes, source.bounds);
        candidate = new Candidate(
            source, mesh, materials, surfaceKinds, triangles, distanceSquared, visible, retained,
            kind, primaryRacer, primaryRoot);
        return true;
    }

    private void ResolveRacerRoots()
    {
        if (_options?.IncludeRacerGeometry != true)
            return;
        DxrRacerSubject subject = DxrRacerSubjectResolver.Resolve();
        NetworkedZeepkistGhost? spectated = subject.Ghost;
        _selectedSubject = subject.Describe();

        SetupCar[] localCars = Resources.FindObjectsOfTypeAll<SetupCar>();
        for (int index = 0; index < localCars.Length; index++)
        {
            SetupCar car = localCars[index];
            if (car != null && car.gameObject.scene.IsValid())
            {
                _allRacerRoots.Add(car.transform);
                if (car.deadRagdoll != null)
                    _allRacerRoots.Add(car.deadRagdoll.transform);
            }
        }

        NetworkedZeepkistGhost[] ghosts = Resources.FindObjectsOfTypeAll<NetworkedZeepkistGhost>();
        for (int index = 0; index < ghosts.Length; index++)
        {
            NetworkedZeepkistGhost ghost = ghosts[index];
            if (ghost == null || !ghost.gameObject.scene.IsValid())
                continue;
            AddGhostRoots(ghost, _allRacerRoots);
            if (ReferenceEquals(ghost, spectated))
                continue;
            Transform root = ghost.ghostModel != null ? ghost.ghostModel.transform : ghost.transform;
            _remoteRacers.Add(new RacerRoot(ghost, (root.position - BuildCenter).sqrMagnitude));
        }

        if (spectated != null)
        {
            AddRoot(subject.PrimaryRoot, _selectedRacerRoots);
            AddRoot(subject.PrimaryRoot, _primaryRacerRoots);
            _selectedRacers++;
        }
        else if (subject.LocalCar != null)
        {
            AddRoot(subject.PrimaryRoot, _selectedRacerRoots);
            AddRoot(subject.SecondaryRoot, _selectedRacerRoots);
            AddRoot(subject.PrimaryRoot, _primaryRacerRoots);
            AddRoot(subject.SecondaryRoot, _primaryRacerRoots);
            _selectedRacers++;
        }

        _remoteRacers.Sort(CompareRacerRoots);
        float radiusSquared = _options.GeometryRadius * _options.GeometryRadius;
        int remoteCount = 0;
        for (int index = 0; index < _remoteRacers.Count && remoteCount < _options.MaxReflectedRemoteRacers; index++)
        {
            if (_remoteRacers[index].DistanceSquared > radiusSquared)
                break;
            AddRoot(DxrRacerSubjectResolver.GetGhostRepresentation(_remoteRacers[index].Ghost), _selectedRacerRoots);
            _selectedRacers++;
            remoteCount++;
        }
    }

    private Material[] MapMaterials(Material[] sourceMaterials, int subMeshCount)
    {
        var mapped = new Material[subMeshCount];
        for (int index = 0; index < mapped.Length; index++)
            mapped[index] = _materialMapper!.GetOrCreate(sourceMaterials[Math.Min(index, sourceMaterials.Length - 1)]);
        return mapped;
    }

    private static DxrSurfaceKind[] ClassifySurfaces(
        Material[] materials,
        int subMeshCount,
        bool primaryRacer)
    {
        var result = new DxrSurfaceKind[subMeshCount];
        for (int index = 0; index < result.Length; index++)
        {
            Material material = materials[Math.Min(index, materials.Length - 1)];
            result[index] = primaryRacer
                ? DxrMaterialMapper.ClassifySelectedRacer(material)
                : DxrMaterialMapper.Classify(material);
        }
        return result;
    }

    private static int CountSupportedTriangles(Mesh mesh, DxrSurfaceKind[] surfaceKinds)
    {
        ulong indexCount = 0;
        for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
        {
            if (surfaceKinds[subMesh] != DxrSurfaceKind.Unsupported)
                indexCount += mesh.GetIndexCount(subMesh);
        }
        ulong triangles = indexCount / 3UL;
        return triangles > int.MaxValue ? int.MaxValue : (int)triangles;
    }

    private static bool IsDynamic(Renderer source)
        => source is SkinnedMeshRenderer || source.GetComponentInParent<Rigidbody>() != null ||
           source.GetComponentInParent<Animator>() != null || source.GetComponentInParent<Animation>() != null;

    private static bool IsUnderAnyRoot(Transform source, List<Transform> roots)
    {
        for (int index = 0; index < roots.Count; index++)
        {
            Transform root = roots[index];
            if (root != null && (source == root || source.IsChildOf(root)))
                return true;
        }
        return false;
    }

    private static Transform? FindContainingRoot(Transform source, List<Transform> roots)
    {
        for (int index = 0; index < roots.Count; index++)
        {
            Transform root = roots[index];
            if (root != null && (source == root || source.IsChildOf(root)))
                return root;
        }
        return null;
    }

    private static bool IsChildPathActive(Transform source, Transform? ignoredRoot)
    {
        if (ignoredRoot == null)
            return source.gameObject.activeInHierarchy;
        Transform? current = source;
        while (current != null && current != ignoredRoot)
        {
            if (!current.gameObject.activeSelf)
                return false;
            current = current.parent;
        }
        return current == ignoredRoot;
    }

    private static void AddRoot(Transform? root, List<Transform> roots)
    {
        if (root != null && !roots.Contains(root))
            roots.Add(root);
    }

    private static void AddGhostRoots(NetworkedZeepkistGhost ghost, List<Transform> roots)
    {
        if (ghost.ghostModel != null)
            roots.Add(ghost.ghostModel.transform);
        if (ghost.cameraManModel != null)
            roots.Add(ghost.cameraManModel.transform);
    }

    private static Material[] CaptureMaterials(Renderer source, bool selectedRacer)
    {
        if (selectedRacer)
        {
            BulldozerTransparenter transparenter = source.GetComponentInParent<BulldozerTransparenter>();
            if (transparenter != null && transparenter.bulldozerRenderer == source &&
                transparenter.regularMaterials != null && transparenter.regularMaterials.Count != 0)
            {
                var materials = new Material[transparenter.regularMaterials.Count];
                transparenter.regularMaterials.CopyTo(materials);
                return materials;
            }
        }
        return source.sharedMaterials;
    }

    private static void SynchronizeSkinned(SkinnedMeshRenderer source, SkinnedMeshRenderer proxy)
    {
        if (proxy.sharedMesh != source.sharedMesh)
            proxy.sharedMesh = source.sharedMesh;
        proxy.localBounds = source.localBounds;
        Mesh mesh = source.sharedMesh;
        if (mesh == null)
            return;
        for (int index = 0; index < mesh.blendShapeCount; index++)
        {
            float weight = source.GetBlendShapeWeight(index);
            if (proxy.GetBlendShapeWeight(index) != weight)
                proxy.SetBlendShapeWeight(index, weight);
        }
    }

    private static void SynchronizeWorldTransform(Transform source, Transform proxy)
    {
        proxy.SetPositionAndRotation(source.position, source.rotation);
        proxy.localScale = source.lossyScale;
    }

    private int CountActiveProxies()
    {
        int count = 0;
        for (int index = 0; index < _proxies.Count; index++)
        {
            if (_proxies[index].LastMask != 0)
                count++;
        }
        return count;
    }

    private static int CompareStatic(Candidate left, Candidate right)
    {
        int distance = left.DistanceSquared.CompareTo(right.DistanceSquared);
        return distance != 0 ? distance : left.Source.GetInstanceID().CompareTo(right.Source.GetInstanceID());
    }

    private static int CompareDynamic(Candidate left, Candidate right)
    {
        int score = right.Score.CompareTo(left.Score);
        return score != 0 ? score : left.Source.GetInstanceID().CompareTo(right.Source.GetInstanceID());
    }

    private static int CompareRacerRoots(RacerRoot left, RacerRoot right)
    {
        int distance = left.DistanceSquared.CompareTo(right.DistanceSquared);
        return distance != 0 ? distance : left.Ghost.GetInstanceID().CompareTo(right.Ghost.GetInstanceID());
    }

    private static bool IsProxy(Renderer renderer)
        => renderer.gameObject.name.IndexOf("[ZeepCentraal DXR", StringComparison.Ordinal) >= 0;

    private void ReleaseRuntimeResources()
    {
        _accelerationStructure?.Release();
        _accelerationStructure = null;
        if (_proxyRoot != null)
            UnityEngine.Object.Destroy(_proxyRoot);
        _proxyRoot = null;
        _proxies.Clear();
        _staticCandidates.Clear();
        _dynamicCandidates.Clear();
        _racerCandidates.Clear();
        _selectedCandidates.Clear();
        _selectedRacerRoots.Clear();
        _primaryRacerRoots.Clear();
        _allRacerRoots.Clear();
        _remoteRacers.Clear();
        _selectedDynamicIds.Clear();
        _sources = null;
        _materialMapper?.Dispose();
        _materialMapper = null;
        _options = null;
        _sourceIndex = 0;
        _candidateIndex = 0;
        _selectedStaticTriangles = 0;
        _selectedDynamicTriangles = 0;
        _selectedRacers = 0;
        _rejectedMaterials = 0;
        _selectedSubject = "none";
        HasDynamicGeometry = false;
        _warnedSkinnedFailure = false;
    }

    private sealed class Candidate
    {
        public Candidate(Renderer source, Mesh mesh, Material[] materials, DxrSurfaceKind[] surfaceKinds,
            int triangles, float distanceSquared, bool visible, bool retained, DxrGeometryKind kind,
            bool primaryRacer, Transform? visibilityRoot)
        {
            Source = source;
            Mesh = mesh;
            Materials = materials;
            SurfaceKinds = surfaceKinds;
            Triangles = triangles;
            DistanceSquared = distanceSquared;
            Kind = kind;
            PrimaryRacer = primaryRacer;
            VisibilityRoot = visibilityRoot;
            Score = (visible ? 2f : 1f) * (retained ? 1.15f : 1f) / Math.Max(1f, distanceSquared);
        }

        public Renderer Source { get; }
        public Mesh Mesh { get; }
        public Material[] Materials { get; }
        public DxrSurfaceKind[] SurfaceKinds { get; }
        public int Triangles { get; }
        public float DistanceSquared { get; }
        public float Score { get; }
        public DxrGeometryKind Kind { get; }
        public bool PrimaryRacer { get; }
        public Transform? VisibilityRoot { get; }
    }

    private sealed class ProxyEntry
    {
        public ProxyEntry(Renderer source, Renderer proxy, MeshFilter? sourceMeshFilter, MeshFilter? proxyMeshFilter,
            SkinnedMeshRenderer? sourceSkinned, SkinnedMeshRenderer? proxySkinned, DxrGeometryKind kind,
            bool primaryRacer, Transform? visibilityRoot, uint instanceMask,
            MaterialPropertyBlock propertyBlock, DxrSurfaceKind[] surfaceKinds)
        {
            Source = source;
            Proxy = proxy;
            SourceMeshFilter = sourceMeshFilter;
            ProxyMeshFilter = proxyMeshFilter;
            SourceSkinned = sourceSkinned;
            ProxySkinned = proxySkinned;
            Kind = kind;
            PrimaryRacer = primaryRacer;
            VisibilityRoot = visibilityRoot;
            InstanceMask = instanceMask;
            LastMask = instanceMask;
            PropertyBlock = propertyBlock;
            SurfaceKinds = surfaceKinds;
        }

        public Renderer Source { get; }
        public Renderer Proxy { get; }
        public MeshFilter? SourceMeshFilter { get; }
        public MeshFilter? ProxyMeshFilter { get; }
        public SkinnedMeshRenderer? SourceSkinned { get; }
        public SkinnedMeshRenderer? ProxySkinned { get; }
        public DxrGeometryKind Kind { get; }
        public bool PrimaryRacer { get; }
        public Transform? VisibilityRoot { get; }
        public uint InstanceMask { get; }
        public uint LastMask { get; set; }
        public MaterialPropertyBlock PropertyBlock { get; }
        public DxrSurfaceKind[] SurfaceKinds { get; }
        public bool Failed { get; set; }
    }

    private readonly struct RacerRoot
    {
        public RacerRoot(NetworkedZeepkistGhost ghost, float distanceSquared)
        {
            Ghost = ghost;
            DistanceSquared = distanceSquared;
        }

        public NetworkedZeepkistGhost Ghost { get; }
        public float DistanceSquared { get; }
    }

    private enum BuildStage
    {
        Idle,
        Scanning,
        CreatingProxies,
        BuildingAccelerationStructure,
        Ready,
        Faulted,
    }
}
