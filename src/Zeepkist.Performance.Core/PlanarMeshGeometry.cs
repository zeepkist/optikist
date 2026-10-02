using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

public sealed class PlanarMeshFace
{
    public int MaterialIndex;
    public NumericVector Point, Normal;
    public int[] Indices = Array.Empty<int>();
}

// Value-only worker input. UV seams weld by position; opposite winding never joins.
public static class PlanarMeshGeometry
{
    private struct Triangle { public int A, B, C, Material; public NumericVector Point, Normal; public double Area; }
    public static PlanarMeshFace[] Build(NumericVector[] vertices, int[][] submeshes)
    {
        var welded = new Dictionary<(float, float, float), int>();
        var ids = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            if (!Finite(v.X) || !Finite(v.Y) || !Finite(v.Z)) return Array.Empty<PlanarMeshFace>();
            var key = (v.X, v.Y, v.Z);
            if (!welded.TryGetValue(key, out int id)) { id = welded.Count; welded.Add(key, id); }
            ids[i] = id;
        }
        var triangles = new List<Triangle>(); double totalArea = 0;
        for (int material = 0; material < submeshes.Length; material++)
        {
            var indices = submeshes[material];
            if (indices.Length % 3 != 0) return Array.Empty<PlanarMeshFace>();
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if ((uint)a >= vertices.Length || (uint)b >= vertices.Length || (uint)c >= vertices.Length) return Array.Empty<PlanarMeshFace>();
                var p = vertices[a]; var u = Subtract(vertices[b], p); var v = Subtract(vertices[c], p);
                var n = new NumericVector(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
                double length = Math.Sqrt(Dot(n, n));
                if (length <= 1e-10 || double.IsInfinity(length)) continue;
                n = new NumericVector((float)(n.X / length), (float)(n.Y / length), (float)(n.Z / length));
                triangles.Add(new Triangle { A = a, B = b, C = c, Material = material, Point = p, Normal = n, Area = length * 0.5 });
                totalArea += length * 0.5;
            }
        }
        var parents = new int[triangles.Count];
        for (int i = 0; i < parents.Length; i++) parents[i] = i;
        int Root(int index) { while (parents[index] != index) { parents[index] = parents[parents[index]]; index = parents[index]; } return index; }
        var edges = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            void Edge(int a, int b)
            {
                a = ids[a]; b = ids[b]; var key = (t.Material, Math.Min(a, b), Math.Max(a, b));
                if (!edges.TryGetValue(key, out int other)) { edges.Add(key, i); return; }
                var n = triangles[other];
                if (Dot(t.Normal, n.Normal) >= 0.99999 && Math.Abs(Dot(t.Normal, Subtract(n.Point, t.Point))) <= 0.0001)
                    parents[Root(i)] = Root(other);
            }
            Edge(t.A, t.B); Edge(t.B, t.C); Edge(t.C, t.A);
        }
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < triangles.Count; i++)
        { int root = Root(i); if (!groups.TryGetValue(root, out var group)) { group = new List<int>(); groups.Add(root, group); } group.Add(i); }
        var result = new List<PlanarMeshFace>();
        foreach (var group in groups.Values)
        {
            double area = 0; foreach (int index in group) area += triangles[index].Area;
            // Small facets of curved geometry retain cubemaps/SSR. Cube faces qualify independently.
            if (group.Count < 2 || area < totalArea * 0.05) continue;
            var first = triangles[group[0]]; var indices = new int[group.Count * 3]; int at = 0;
            bool planar = true;
            foreach (int index in group)
            {
                var t = triangles[index];
                foreach (int vertex in new[] { t.A, t.B, t.C })
                    if (Math.Abs(Dot(first.Normal, Subtract(vertices[vertex], first.Point))) > 0.0001) planar = false;
                indices[at++] = t.A; indices[at++] = t.B; indices[at++] = t.C;
            }
            if (planar) result.Add(new PlanarMeshFace { MaterialIndex = first.Material, Point = first.Point, Normal = first.Normal, Indices = indices });
        }
        return result.ToArray();
    }
    public static bool Reflective(bool supportedShader, bool opaque, float smoothness, bool reflections)
        => supportedShader && opaque && reflections && Finite(smoothness) && smoothness >= 0.9f;
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static NumericVector Subtract(NumericVector a, NumericVector b) => new NumericVector(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    private static double Dot(NumericVector a, NumericVector b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
}
