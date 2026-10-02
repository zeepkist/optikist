using System;
using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class LightSpatialIndexTests
{
    private static NumericViewer View(float x, float radius) => new NumericViewer
    {
        P0 = new NumericPlane { Normal = new NumericVector(1, 0, 0), Distance = radius - x },
        P1 = new NumericPlane { Normal = new NumericVector(-1, 0, 0), Distance = radius + x },
        P2 = new NumericPlane { Normal = new NumericVector(0, 1, 0), Distance = radius },
        P3 = new NumericPlane { Normal = new NumericVector(0, -1, 0), Distance = radius },
        P4 = new NumericPlane { Normal = new NumericVector(0, 0, 1), Distance = radius },
        P5 = new NumericPlane { Normal = new NumericVector(0, 0, -1), Distance = radius },
    };
    private static NumericBounds Box(float x, float extent) => new NumericBounds
    { Center = new NumericVector(x, 0, 0), Extents = new NumericVector(extent, extent, extent) };

    [Fact]
    public void QueriesMatchFullScanAcrossMovesLargeBoundsAndMultipleViews()
    {
        var random = new Random(27); var entries = new List<LightSpatialEntry>();
        for (int index = 0; index < 2000; index++) entries.Add(new LightSpatialEntry(index, Box((float)random.NextDouble() * 2000 - 1000, (float)random.NextDouble() * 80)));
        entries.Add(new LightSpatialEntry(2000, Box(1000, 1005))); // Outside center still illuminates visible space.
        entries.Add(new LightSpatialEntry(2001, Box(float.NaN, 10)));
        var tree = new LightSpatialIndex(); tree.Rebuild(entries);
        for (int step = 0; step < 20; step++)
        {
            int moved = random.Next(2000); var box = Box(random.Next(-500, 500), random.Next(1, 100));
            entries[moved] = new LightSpatialEntry(moved, box); Assert.True(tree.Update(moved, box));
            var actual = new HashSet<int>(); var expected = new HashSet<int>();
            foreach (var viewer in new[] { View(step * 17, 40), View(-step * 8, 20) })
            {
                tree.Query(viewer, actual);
                foreach (var entry in entries) if (NumericalPolicy.Intersects(entry.Bounds, viewer, out _)) expected.Add(entry.Id);
            }
            Assert.True(expected.SetEquals(actual));
        }
        Assert.False(tree.Update(-1, Box(0, 1)));
        tree.Rebuild(Array.Empty<LightSpatialEntry>()); Assert.Equal(0, tree.Count);
    }
    [Fact]
    public void StableQueriesAllocateNoManagedMemoryAfterWarmup()
    {
        var entries = new List<LightSpatialEntry>();
        for (int index = 0; index < 3000; index++) entries.Add(new LightSpatialEntry(index, Box(index * 5, 1)));
        var tree = new LightSpatialIndex(); tree.Rebuild(entries); var results = new HashSet<int>(); var viewer = View(100, 20);
        for (int index = 0; index < 20; index++) { results.Clear(); tree.Query(viewer, results); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++) { results.Clear(); tree.Query(viewer, results); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
