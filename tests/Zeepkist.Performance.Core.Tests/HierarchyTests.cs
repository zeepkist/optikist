using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[Collection("Runtime patches")]
public sealed class HierarchyTests
{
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
