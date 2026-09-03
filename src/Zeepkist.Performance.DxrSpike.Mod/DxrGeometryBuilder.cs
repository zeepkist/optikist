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

internal sealed class DxrGeometryBuilder : IDisposable
{
    private const string ProxyName = "[ZeepCentraal DXR Proxy]";
    private const string BuildSampleName = "ZeepCentraal DXR Acceleration Structure Build";
    private const double FrameBudgetMilliseconds = 4d;

    private readonly ManualLogSource _logger;
    private readonly Stopwatch _frameWatch = new Stopwatch();
    private readonly List<Candidate> _candidates = new List<Candidate>(2048);
    private readonly List<GameObject> _proxyObjects = new List<GameObject>(2048);
    private readonly List<MeshRenderer> _proxyRenderers = new List<MeshRenderer>(2048);

    private DxrMaterialMapper? _materialMapper;
    private RayTracingAccelerationStructure? _accelerationStructure;
    private MeshRenderer[]? _sources;
    private BuildStage _stage;
    private int _sourceIndex;
    private int _candidateIndex;
    private int _selectedTriangles;
    private DxrOptions? _options;
    private Shader? _captureShader;

    public DxrGeometryBuilder(ManualLogSource logger) => _logger = logger;

    public bool IsBuilding => _stage != BuildStage.Idle && _stage != BuildStage.Ready && _stage != BuildStage.Faulted;
    public bool IsReady => _stage == BuildStage.Ready && _accelerationStructure != null;
    public bool HasGeometry => _proxyRenderers.Count != 0;
    public bool IsFaulted => _stage == BuildStage.Faulted;
    public Vector3 BuildCenter { get; private set; }
    public RayTracingAccelerationStructure? AccelerationStructure => IsReady ? _accelerationStructure : null;

    public void Begin(Vector3 center, DxrOptions options, Shader captureShader)
    {
        ReleaseRuntimeResources();
        BuildCenter = center;
        _options = options;
        _captureShader = captureShader;
        _materialMapper = new DxrMaterialMapper(captureShader);
        _sources = Resources.FindObjectsOfTypeAll<MeshRenderer>();
        _sourceIndex = 0;
        _candidateIndex = 0;
        _selectedTriangles = 0;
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
                            _candidates.Sort(CompareCandidates);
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

    public void Dispose()
    {
        ReleaseRuntimeResources();
        _stage = BuildStage.Idle;
    }

    private bool ScanNext()
    {
        if (_sources == null || _sourceIndex >= _sources.Length)
            return false;

        MeshRenderer source = _sources[_sourceIndex++];
        if (!TryCreateCandidate(source, out Candidate? candidate))
            return true;

        _candidates.Add(candidate!);
        return true;
    }

    private bool CreateNextProxy()
    {
        if (_candidateIndex >= _candidates.Count)
            return false;

        Candidate candidate = _candidates[_candidateIndex++];
        if (_options == null || candidate.DistanceSquared > _options.GeometryRadius * _options.GeometryRadius)
        {
            _candidateIndex = _candidates.Count;
            return false;
        }

        if (candidate.Triangles == 0 || candidate.Triangles > _options.MaxTracedTriangles - _selectedTriangles)
            return true;
        if (candidate.Source == null || candidate.Mesh == null || _materialMapper == null)
            return true;

        var proxy = new GameObject(ProxyName)
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = candidate.Source.gameObject.layer,
        };
        proxy.transform.SetParent(candidate.Source.transform, false);
        proxy.transform.localPosition = Vector3.zero;
        proxy.transform.localRotation = Quaternion.identity;
        proxy.transform.localScale = Vector3.one;

        MeshFilter meshFilter = proxy.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = candidate.Mesh;
        MeshRenderer proxyRenderer = proxy.AddComponent<MeshRenderer>();
        proxyRenderer.sharedMaterials = MapMaterials(candidate.Materials, candidate.Mesh.subMeshCount);
        proxyRenderer.shadowCastingMode = ShadowCastingMode.Off;
        proxyRenderer.receiveShadows = false;
        proxyRenderer.lightProbeUsage = LightProbeUsage.Off;
        proxyRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        proxyRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        proxyRenderer.allowOcclusionWhenDynamic = false;

        _proxyObjects.Add(proxy);
        _proxyRenderers.Add(proxyRenderer);
        _selectedTriangles += candidate.Triangles;
        return true;
    }

    private void BuildAccelerationStructure()
    {
        _sources = null;
        _accelerationStructure = new RayTracingAccelerationStructure();

        var stopwatch = Stopwatch.StartNew();
        for (int index = 0; index < _proxyRenderers.Count; index++)
        {
            MeshRenderer renderer = _proxyRenderers[index];
            Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var flags = new RayTracingSubMeshFlags[mesh.subMeshCount];
            for (int subMesh = 0; subMesh < flags.Length; subMesh++)
                flags[subMesh] = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly;

            _accelerationStructure.AddInstance(renderer, flags, true, false, 0xff, unchecked((uint)renderer.GetInstanceID()));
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
            _logger.LogInfo(
                $"DXR acceleration structure ready: {_proxyRenderers.Count} renderers, {_selectedTriangles:N0} triangles, " +
                $"{_accelerationStructure.GetSize() / (1024d * 1024d):F1} MiB, {stopwatch.Elapsed.TotalMilliseconds:F1} ms build.");
        }
    }

    private bool TryCreateCandidate(MeshRenderer source, out Candidate? candidate)
    {
        candidate = null;
        if (source == null)
            return false;

        Scene scene = source.gameObject.scene;
        MeshFilter meshFilter = source.GetComponent<MeshFilter>();
        Mesh? mesh = meshFilter == null ? null : meshFilter.sharedMesh;
        Material[] materials = source.sharedMaterials;
        Rigidbody body = source.GetComponentInParent<Rigidbody>();
        bool dynamicBody = body != null && !body.isKinematic;
        bool opaque = materials.Length != 0;
        for (int index = 0; index < materials.Length && opaque; index++)
            opaque = DxrMaterialMapper.IsOpaque(materials[index]);

        var input = new DxrGeometryEligibilityInput(
            scene.IsValid() && scene.isLoaded && scene == SceneManager.GetActiveScene(),
            source.gameObject.activeInHierarchy,
            source.enabled,
            mesh != null && mesh.subMeshCount != 0,
            opaque,
            IsExcludedLayer(source.gameObject.layer),
            false,
            dynamicBody,
            source.name.IndexOf(ProxyName, StringComparison.Ordinal) >= 0 || source.gameObject.name == ProxyName);
        if (!DxrGeometryEligibility.IsEligible(input) || mesh == null)
            return false;

        int triangles = CountTriangles(mesh);
        float distanceSquared = source.bounds.SqrDistance(BuildCenter);
        candidate = new Candidate(source, mesh, materials, triangles, distanceSquared);
        return true;
    }

    private Material[] MapMaterials(Material[] sourceMaterials, int subMeshCount)
    {
        var mapped = new Material[subMeshCount];
        for (int index = 0; index < mapped.Length; index++)
        {
            Material source = sourceMaterials[Math.Min(index, sourceMaterials.Length - 1)];
            mapped[index] = _materialMapper!.GetOrCreate(source);
        }

        return mapped;
    }

    private static int CountTriangles(Mesh mesh)
    {
        ulong indexCount = 0;
        for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            indexCount += mesh.GetIndexCount(subMesh);
        ulong triangles = indexCount / 3UL;
        return triangles > int.MaxValue ? int.MaxValue : (int)triangles;
    }

    private static int CompareCandidates(Candidate left, Candidate right)
    {
        int distance = left.DistanceSquared.CompareTo(right.DistanceSquared);
        return distance != 0 ? distance : left.Source.GetInstanceID().CompareTo(right.Source.GetInstanceID());
    }

    private static bool IsExcludedLayer(int layer)
    {
        string name = LayerMask.LayerToName(layer);
        return Contains(name, "player") ||
               Contains(name, "soapbox") ||
               Contains(name, "character") ||
               Contains(name, "ragdoll") ||
               Contains(name, "ghost") ||
               Contains(name, "ui") ||
               Contains(name, "particle");
    }

    private static bool Contains(string value, string fragment)
        => value.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

    private void ReleaseRuntimeResources()
    {
        _accelerationStructure?.Release();
        _accelerationStructure = null;

        for (int index = 0; index < _proxyObjects.Count; index++)
        {
            if (_proxyObjects[index] != null)
                UnityEngine.Object.Destroy(_proxyObjects[index]);
        }

        _proxyObjects.Clear();
        _proxyRenderers.Clear();
        _candidates.Clear();
        _sources = null;
        _materialMapper?.Dispose();
        _materialMapper = null;
        _captureShader = null;
        _sourceIndex = 0;
        _candidateIndex = 0;
        _selectedTriangles = 0;
    }

    private sealed class Candidate
    {
        public Candidate(MeshRenderer source, Mesh mesh, Material[] materials, int triangles, float distanceSquared)
        {
            Source = source;
            Mesh = mesh;
            Materials = materials;
            Triangles = triangles;
            DistanceSquared = distanceSquared;
        }

        public MeshRenderer Source { get; }
        public Mesh Mesh { get; }
        public Material[] Materials { get; }
        public int Triangles { get; }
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
