using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[Collection("Runtime patches")]
public sealed class HierarchyTests
{
    private static List<GameObject> ReferenceTraversal(GameObject root)
    {
        var result = new List<GameObject> { root };
        foreach (var child in root.transform.Children)
        {
            result.Add(child.gameObject);
            if (child.childCount > 0) result.AddRange(ReferenceTraversal(child.gameObject));
        }
        return result;
    }

    [Fact]
    public void BranchingTreePreservesReferencesAndReducesManagedAllocation()
    {
        var root = new GameObject();
        for (int i = 0; i < 100; i++)
        {
            var branch = new GameObject();
            root.transform.Children.Add(branch.transform);
            for (int j = 0; j < 4; j++) branch.transform.Children.Add(new GameObject().transform);
        }
        bool active = PerformanceRuntime.Active;
        var previous = PerformanceRuntime.Options;
        try
        {
            PerformanceRuntime.Active = true;
            PerformanceRuntime.Options = new PerformanceOptions();
            List<GameObject> result = null!;
            HierarchyPatches.Prefix(root, ref result);
            var reference = ReferenceTraversal(root);
            Assert.Equal(reference, result);
            long start = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) reference = ReferenceTraversal(root);
            long middle = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) HierarchyPatches.Prefix(root, ref result);
            long end = System.GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(reference, result);
            Assert.True(end - middle < middle - start);
            System.Console.WriteLine($"100 traversals, managed bytes, list per branch {middle - start}, single list {end - middle}");
        }
        finally { PerformanceRuntime.Options = previous; PerformanceRuntime.Active = active; }
    }

    [Fact]
    public void V18TraversalDuplicatesBranchesButNotLeavesAndHonorsDisable()
    {
        var root = new GameObject();
        var branch = new GameObject();
        var leaf = new GameObject();
        var last = new GameObject();
        root.transform.Children.Add(branch.transform);
        root.transform.Children.Add(last.transform);
        branch.transform.Children.Add(leaf.transform);
        var previous = PerformanceRuntime.Options;
        bool active = PerformanceRuntime.Active;
        try
        {
            PerformanceRuntime.Options = new PerformanceOptions();
            PerformanceRuntime.Active = true;
            List<GameObject> result = null!;
            Assert.False(HierarchyPatches.Prefix(root, ref result));
            Assert.Equal(new[] { root, branch, branch, leaf, last }, result);
            var first = result;
            Assert.False(HierarchyPatches.Prefix(leaf, ref result));
            Assert.Single(result);
            Assert.Equal(5, first.Count);
            PerformanceRuntime.Options.EnableMeshLodOptimization = false;
            Assert.True(HierarchyPatches.Prefix(root, ref result));
            PerformanceRuntime.Active = false;
            PerformanceRuntime.Options.EnableMeshLodOptimization = true;
            Assert.True(HierarchyPatches.Prefix(root, ref result));
        }
        finally { PerformanceRuntime.Options = previous; PerformanceRuntime.Active = active; }
    }
}
