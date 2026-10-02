using System;
using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PlanarMeshGeometryTests
{
    [Fact]
    public void CubeHasSixSeparateFacesWithOnlyTheirOwnTriangles()
    {
        var vertices = new List<NumericVector>(); var indices = new List<int>();
        foreach (var axes in new[] { (0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0) })
        {
            int at = vertices.Count;
            foreach (var corners in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                var point = new float[3]; point[axes.Item1] = axes.Item2 < axes.Item3 ? -1 : 1;
                point[axes.Item2] = corners.Item1; point[axes.Item3] = corners.Item2;
                vertices.Add(new NumericVector(point[0], point[1], point[2]));
            }
            indices.AddRange(new[] { at, at + 1, at + 2, at, at + 2, at + 3 });
        }
        var faces = PlanarMeshGeometry.Build(vertices.ToArray(), new[] { indices.ToArray() });
        Assert.Equal(6, faces.Length);
        Assert.All(faces, face => Assert.Equal(6, face.Indices.Length));
    }
    [Fact]
    public void JoinsUvSeamsButNotDisconnectedPlanesOrDifferentMaterials()
    {
        var vertices = new[] { new NumericVector(0, 0, 0), new NumericVector(1, 0, 0), new NumericVector(1, 1, 0),
            new NumericVector(0, 0, 0), new NumericVector(1, 1, 0), new NumericVector(0, 1, 0) };
        Assert.Single(PlanarMeshGeometry.Build(vertices, new[] { new[] { 0, 1, 2, 3, 4, 5 } }));
        Assert.Empty(PlanarMeshGeometry.Build(vertices, new[] { new[] { 0, 1, 2 }, new[] { 3, 4, 5 } }));
        var disconnected = new List<NumericVector>(vertices);
        foreach (var v in vertices) disconnected.Add(new NumericVector(v.X + 10, v.Y, v.Z));
        Assert.Equal(2, PlanarMeshGeometry.Build(disconnected.ToArray(), new[] { new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 } }).Length);
    }
    [Fact]
    public void WarpedAndInvalidGeometryRetainsExistingReflections()
    {
        var vertices = new[] { new NumericVector(0, 0, 0), new NumericVector(1, 0, 0), new NumericVector(1, 1, 0), new NumericVector(0, 1, 0.5f) };
        Assert.Empty(PlanarMeshGeometry.Build(vertices, new[] { new[] { 0, 1, 2, 0, 2, 3 } }));
        Assert.Empty(PlanarMeshGeometry.Build(vertices, new[] { new[] { 0, 1, 99 } }));
        vertices[0].X = float.NaN;
        Assert.Empty(PlanarMeshGeometry.Build(vertices, new[] { new[] { 0, 1, 2 } }));
    }
    [Theory]
    [InlineData(true, true, 0.9f, true, true)]
    [InlineData(true, true, 0.899f, true, false)]
    [InlineData(true, false, 1f, true, false)]
    [InlineData(false, true, 1f, true, false)]
    [InlineData(true, true, 1f, false, false)]
    [InlineData(true, true, float.NaN, true, false)]
    public void ReflectiveEligibilityPreservesUnsupportedMaterials(bool shader, bool opaque, float smoothness, bool reflections, bool expected)
        => Assert.Equal(expected, PlanarMeshGeometry.Reflective(shader, opaque, smoothness, reflections));
}
