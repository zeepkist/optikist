using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

internal sealed class PlanarCandidate
{
    public MeshRenderer Renderer = null!;
    public MeshFilter? Filter;
    public Mesh SourceMesh = null!, DrawMesh = null!;
    public int DrawSubmesh, MaterialIndex;
    public Vector3 LocalPoint, LocalNormal;
    public Bounds LocalBounds;
    public PlanarReflectionSurface? Manual;
    public float Strength => Manual == null ? 0.9f : Manual.Strength;
    public float MaxDistance => Manual == null ? 80 : Manual.MaxDistance;
    public Transform Transform => Renderer.transform;
}

// Main Unity thread. Notify after mutating shared static geometry in place.
public static class PlanarReflectionGeometryApi
{
    public static void Invalidate(Mesh mesh)
    { PlanarReflectionRuntime.Invalidate(mesh); AutomaticPlanarDiscovery.Invalidate(mesh); }
}

internal static class AutomaticPlanarDiscovery
{
    private sealed class Geometry
    {
        public Mesh Source = null!, Draw = null!;
        public Vector3[] Vertices = null!;
        public Task<PlanarMeshFace[]>? Work;
        public PlanarMeshFace[] Faces = Array.Empty<PlanarMeshFace>();
        public Bounds[] Bounds = Array.Empty<Bounds>();
        public int Built;
        public bool Ready;
    }
    private sealed class Record
    {
        public Mesh Mesh = null!;
        public readonly List<PlanarCandidate> Faces = new List<PlanarCandidate>();
        public Matrix4x4 Matrix;
        public readonly List<(int, int, int)> Cells = new List<(int, int, int)>();
    }
    private static readonly Dictionary<Mesh, Geometry> Geometries = new Dictionary<Mesh, Geometry>();
    private static readonly Dictionary<MeshRenderer, Record> Records = new Dictionary<MeshRenderer, Record>();
    private static readonly Dictionary<(int, int, int), List<PlanarCandidate>> Cells = new Dictionary<(int, int, int), List<PlanarCandidate>>();
    private static readonly List<PlanarCandidate> Large = new List<PlanarCandidate>();
    private static readonly List<MeshRenderer> Renderers = new List<MeshRenderer>(16);
    private static readonly List<Material> Materials = new List<Material>(4);
    private static readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
    private static readonly Stopwatch Clock = new Stopwatch();
    private static Geometry? _pending;
    private static GameMaster? _master;
    private static int _cursor;
    private static int _rendererCursor;
    private static readonly int Glossiness = Shader.PropertyToID("_Glossiness"), GlossMapScale = Shader.PropertyToID("_GlossMapScale"),
        Smoothness = Shader.PropertyToID("_Smoothness"), Reflections = Shader.PropertyToID("_GlossyReflections");
    internal static int Count { get; private set; }

    public static void Tick()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections) { if (_master != null) Reset(); return; }
        UnityEngine.Profiling.Profiler.BeginSample("Optikist Planar Discovery");
        try { TickCore(); }
        finally { UnityEngine.Profiling.Profiler.EndSample(); }
    }
    private static void TickCore()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections || ReflectionSuppressionApi.IsSuppressed)
        { if (_master != null) Reset(); return; }
        var master = PlayerManager.Instance == null ? null : PlayerManager.Instance.currentMaster;
        if (!ReferenceEquals(master, _master)) { Reset(); _master = master; }
        if (master == null || !master.everythingLoaded) return;
        Clock.Restart();
        if (_pending != null)
        {
            FinishGeometry(_pending);
            if (!_pending.Ready) return;
            _pending = null;
        }
        var blocks = master.allBlockPropertiesInThisLevel;
        int scanned = 0;
        while (scanned < Math.Min(blocks.Count, 64) && Clock.Elapsed.TotalMilliseconds < 2)
        {
            if (_rendererCursor < Renderers.Count)
            {
                var renderer = Renderers[_rendererCursor];
                if (renderer != null && renderer.GetComponent<PlanarReflectionSurface>() == null) Discover(renderer);
                if (_pending != null) return;
                _rendererCursor++; continue;
            }
            scanned++;
            if (_cursor >= blocks.Count) _cursor = 0;
            var block = blocks[_cursor++];
            if (block == null || block.placeDynamic) continue;
            Renderers.Clear(); block.GetComponentsInChildren(false, Renderers);
            _rendererCursor = 0;
        }
    }
    private static bool Reflective(MeshRenderer renderer, int materialIndex)
    {
        renderer.GetSharedMaterials(Materials);
        if (materialIndex >= Materials.Count) return false;
        var material = Materials[materialIndex]; if (material == null || material.shader == null) return false;
        string shader = material.shader.name;
        bool supported = shader == "Standard" || shader == "Standard (Specular setup)" || shader.StartsWith("UVFree/StandardMetallic/", StringComparison.Ordinal) || shader.StartsWith("UVFree/StandardSpecular/", StringComparison.Ordinal);
        bool opaque = material.renderQueue <= 2500 && material.GetTag("RenderType", false, "Opaque") == "Opaque" &&
            !material.IsKeywordEnabled("_ALPHABLEND_ON") && !material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") && !material.IsKeywordEnabled("_ALPHATEST_ON");
        renderer.GetPropertyBlock(Block, materialIndex);
        if (Block.isEmpty) renderer.GetPropertyBlock(Block);
        float Value(int id, float fallback) => Block.HasFloat(id) ? Block.GetFloat(id) : material.HasProperty(id) ? material.GetFloat(id) : fallback;
        bool mapped = material.HasProperty("_UsingMetallicGlossMap") && material.GetFloat("_UsingMetallicGlossMap") > 0.5f || material.IsKeywordEnabled("_METALLICGLOSSMAP") || material.IsKeywordEnabled("_SPECGLOSSMAP");
        float smoothness = mapped ? Value(GlossMapScale, 1) : Value(Glossiness, Value(Smoothness, 0));
        return PlanarMeshGeometry.Reflective(supported, opaque, smoothness, Value(Reflections, 1) > 0.5f);
    }
    private static void Discover(MeshRenderer renderer)
    {
        var filter = renderer.GetComponent<MeshFilter>(); var mesh = filter == null ? null : filter.sharedMesh;
        if (mesh == null || !mesh.isReadable || mesh.vertexCount > 65536 || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
        { Remove(renderer); return; }
        bool reflective = false;
        for (int i = 0; i < mesh.subMeshCount; i++) if (Reflective(renderer, i)) { reflective = true; break; }
        if (!reflective) { Remove(renderer); return; }
        if (!Geometries.TryGetValue(mesh, out var geometry))
        {
            long count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) { if (mesh.GetTopology(i) != MeshTopology.Triangles) return; count += mesh.GetIndexCount(i); }
            if (count > 196608) return;
            var vertices = mesh.vertices; var indices = new int[mesh.subMeshCount][];
            for (int i = 0; i < indices.Length; i++) indices[i] = mesh.GetIndices(i);
            geometry = new Geometry { Source = mesh, Vertices = vertices };
            geometry.Work = Task.Run(() =>
            {
                var values = new NumericVector[vertices.Length];
                for (int i = 0; i < values.Length; i++) values[i] = new NumericVector(vertices[i].x, vertices[i].y, vertices[i].z);
                return PlanarMeshGeometry.Build(values, indices);
            });
            Geometries.Add(mesh, geometry); _pending = geometry; return;
        }
        if (!geometry.Ready || geometry.Faces.Length == 0) return;
        Matrix4x4 matrix = renderer.transform.localToWorldMatrix;
        if (Records.TryGetValue(renderer, out var current) && current.Mesh == mesh && current.Matrix == matrix)
        {
            bool same = true;
            for (int i = 0; i < geometry.Faces.Length; i++)
            {
                bool included = current.Faces.Exists(face => face.DrawSubmesh == i);
                if (included != Reflective(renderer, geometry.Faces[i].MaterialIndex)) { same = false; break; }
            }
            if (same) return;
        }
        Remove(renderer); var record = new Record { Mesh = mesh, Matrix = matrix };
        for (int i = 0; i < geometry.Faces.Length; i++)
        {
            var face = geometry.Faces[i]; if (!Reflective(renderer, face.MaterialIndex)) continue;
            var candidate = new PlanarCandidate { Renderer = renderer, Filter = filter, SourceMesh = mesh, DrawMesh = geometry.Draw, DrawSubmesh = i,
                MaterialIndex = face.MaterialIndex, LocalPoint = new Vector3(face.Point.X, face.Point.Y, face.Point.Z),
                LocalNormal = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z), LocalBounds = geometry.Bounds[i] };
            record.Faces.Add(candidate); Count++;
            var bounds = WorldBounds(matrix, candidate.LocalBounds); var min = Cell(bounds.min); var max = Cell(bounds.max);
            long cells = (long)(max.Item1 - min.Item1 + 1) * (max.Item2 - min.Item2 + 1) * (max.Item3 - min.Item3 + 1);
            if (cells > 64 || cells <= 0) { Large.Add(candidate); continue; }
            for (int x = min.Item1; x <= max.Item1; x++) for (int y = min.Item2; y <= max.Item2; y++) for (int z = min.Item3; z <= max.Item3; z++)
            {
                var key = (x, y, z);
                if (!Cells.TryGetValue(key, out var list)) { list = new List<PlanarCandidate>(); Cells.Add(key, list); }
                list.Add(candidate); if (!record.Cells.Contains(key)) record.Cells.Add(key);
            }
        }
        Records.Add(renderer, record);
    }
    private static void FinishGeometry(Geometry geometry)
    {
        if (geometry.Work != null)
        {
            if (!geometry.Work.IsCompleted) return;
            if (geometry.Work.IsFaulted || geometry.Source == null) { geometry.Ready = true; geometry.Work = null; return; }
            geometry.Faces = geometry.Work.Result; geometry.Work = null;
            if (geometry.Faces.Length == 0) { geometry.Vertices = Array.Empty<Vector3>(); geometry.Ready = true; return; }
            geometry.Draw = new Mesh { name = "Optikist Planar Faces", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            geometry.Draw.vertices = geometry.Vertices; geometry.Draw.subMeshCount = geometry.Faces.Length;
            geometry.Bounds = new Bounds[geometry.Faces.Length];
        }
        while (geometry.Built < geometry.Faces.Length && Clock.Elapsed.TotalMilliseconds < 2)
        {
            int i = geometry.Built++; var indices = geometry.Faces[i].Indices;
            geometry.Draw.SetTriangles(indices, i, false);
            var bounds = new Bounds(geometry.Vertices[indices[0]], Vector3.zero);
            foreach (int index in indices) bounds.Encapsulate(geometry.Vertices[index]);
            geometry.Bounds[i] = bounds;
        }
        if (geometry.Built != geometry.Faces.Length) return;
        geometry.Draw.RecalculateBounds(); geometry.Draw.UploadMeshData(true); geometry.Vertices = Array.Empty<Vector3>(); geometry.Ready = true;
    }
    private static readonly HashSet<PlanarCandidate> Seen = new HashSet<PlanarCandidate>();
    public static void Collect(Camera camera, Plane[] planes, List<PlanarCandidate> output)
    {
        Seen.Clear(); var center = Cell(camera.transform.position);
        void Add(List<PlanarCandidate> candidates)
        {
            foreach (var candidate in candidates)
            {
                if (!Seen.Add(candidate) || candidate.Renderer == null || candidate.Filter == null || candidate.Filter.sharedMesh != candidate.SourceMesh) continue;
                var bounds = WorldBounds(candidate.Transform.localToWorldMatrix, candidate.LocalBounds);
                if (!GeometryUtility.TestPlanesAABB(planes, bounds) || bounds.SqrDistance(camera.transform.position) > 6400) continue;
                float score = bounds.size.sqrMagnitude / Mathf.Max(1, (bounds.center - camera.transform.position).sqrMagnitude);
                int at = 0;
                while (at < output.Count && Score(output[at], camera) >= score) at++;
                if (at < 16) { output.Insert(at, candidate); if (output.Count > 16) output.RemoveAt(16); }
            }
        }
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
            if (Cells.TryGetValue((center.Item1 + x, center.Item2 + y, center.Item3 + z), out var list)) Add(list);
        Add(Large);
    }
    internal static float Score(PlanarCandidate candidate, Camera camera)
    {
        var bounds = WorldBounds(candidate.Transform.localToWorldMatrix, candidate.LocalBounds);
        return bounds.size.sqrMagnitude / Mathf.Max(1, (bounds.center - camera.transform.position).sqrMagnitude);
    }
    internal static Bounds WorldBounds(Matrix4x4 matrix, Bounds local)
    {
        var extents = local.extents; var x = matrix.MultiplyVector(new Vector3(extents.x, 0, 0));
        var y = matrix.MultiplyVector(new Vector3(0, extents.y, 0)); var z = matrix.MultiplyVector(new Vector3(0, 0, extents.z));
        return new Bounds(matrix.MultiplyPoint(local.center), new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
            Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)) * 2);
    }
    private static (int, int, int) Cell(Vector3 point) => (Mathf.FloorToInt(point.x / 80), Mathf.FloorToInt(point.y / 80), Mathf.FloorToInt(point.z / 80));
    private static void Remove(MeshRenderer renderer)
    {
        if (!Records.TryGetValue(renderer, out var record)) return;
        foreach (var cell in record.Cells)
        {
            var list = Cells[cell]; foreach (var face in record.Faces) list.Remove(face);
            if (list.Count == 0) Cells.Remove(cell);
        }
        foreach (var face in record.Faces) Large.Remove(face);
        Count -= record.Faces.Count; Records.Remove(renderer);
    }
    internal static void Invalidate(Mesh mesh)
    {
        if (!Geometries.TryGetValue(mesh, out var geometry)) return;
        var removed = new List<MeshRenderer>();
        foreach (var record in Records) if (record.Value.Mesh == mesh) removed.Add(record.Key);
        foreach (var renderer in removed) Remove(renderer);
        if (geometry.Draw != null) UnityEngine.Object.Destroy(geometry.Draw);
        if (ReferenceEquals(_pending, geometry)) _pending = null;
        Geometries.Remove(mesh);
    }
    public static void Reset()
    {
        foreach (var geometry in Geometries.Values) if (geometry.Draw != null) UnityEngine.Object.Destroy(geometry.Draw);
        Geometries.Clear(); Records.Clear(); Cells.Clear(); Large.Clear(); Seen.Clear(); _pending = null; _master = null; _cursor = 0; Count = 0;
        Renderers.Clear(); Materials.Clear(); _rendererCursor = 0;
    }
}
