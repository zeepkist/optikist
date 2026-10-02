using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class LightSelectionOptimizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OptimizedSelectionAndInputOrderingMatchLegacyAcrossRandomBudgets(bool duplicateIds)
    {
        var random = new Random(182);
        var workspace = new CustomLightBudgetWorkspace();
        for (int iteration = 0; iteration < 250; iteration++)
        {
            var original = Enumerable.Range(0, random.Next(1, 500)).Select(id =>
                new CustomLightBudgetCandidate(duplicateIds ? id % 17 : id,
                    id % 19 == 0 ? float.NaN : id % 23 == 0 ? float.PositiveInfinity : random.Next(0, 20),
                    random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0,
                    random.Next(0, 8), random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0)).ToList();
            var optimized = new List<CustomLightBudgetCandidate>(original);
            var reference = new List<CustomLightBudgetCandidate>(original);
            var actual = new[] { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
            var expected = new[] { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
            int direct = random.Next(-1, 60), volume = random.Next(-1, 30), faces = random.Next(-1, 30);
            CustomLightBudgetSelector.Select(reference, direct, volume, faces, expected[0], expected[1], expected[2], workspace, false);
            CustomLightBudgetSelector.Select(optimized, direct, volume, faces, actual[0], actual[1], actual[2], workspace);
            for (int index = 0; index < 3; index++) Assert.True(expected[index].SetEquals(actual[index]));
            Assert.Equal(reference, optimized);
        }
    }

    [Fact]
    public void RepeatedSelectionReusesWorkspaceWithoutAllocating()
    {
        var candidates = Enumerable.Range(0, 2000).Select(id => new CustomLightBudgetCandidate(
            id, id, true, true, true, 1, false, false, false)).ToList();
        var workspace = new CustomLightBudgetWorkspace();
        var direct = new HashSet<int>(); var volume = new HashSet<int>(); var shadows = new HashSet<int>();
        for (int iteration = 0; iteration < 5; iteration++)
            CustomLightBudgetSelector.Select(candidates, 48, 12, 12, direct, volume, shadows, workspace);
        long before = GC.GetAllocatedBytesForCurrentThread();
        CustomLightBudgetSelector.Select(candidates, 48, 12, 12, direct, volume, shadows, workspace);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void UniqueRuntimeSelectionMatchesLegacyWithoutReorderingInput()
    {
        var random = new Random(184);
        var workspace = new CustomLightBudgetWorkspace();
        for (int iteration = 0; iteration < 250; iteration++)
        {
            var input = Enumerable.Range(0, random.Next(0, 2000)).Select(id =>
                new CustomLightBudgetCandidate(id,
                    id % 19 == 0 ? float.NaN : id % 23 == 0 ? float.PositiveInfinity : random.Next(0, 20),
                    random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0,
                    random.Next(0, 8), random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0)).ToList();
            var original = input.ToArray();
            var reference = new List<CustomLightBudgetCandidate>(input);
            var actual = new[] { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
            var expected = new[] { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
            int direct = random.Next(-1, 60), volume = random.Next(-1, 30), faces = random.Next(-1, 30);
            CustomLightBudgetSelector.Select(reference, direct, volume, faces, expected[0], expected[1], expected[2], workspace, false);
            CustomLightBudgetSelector.SelectUnique(input, direct, volume, faces, actual[0], actual[1], actual[2], workspace);
            for (int index = 0; index < 3; index++) Assert.True(expected[index].SetEquals(actual[index]));
            Assert.Equal(original, input);
        }
    }

    [Fact]
    public void RepeatedUniqueRuntimeSelectionDoesNotAllocate()
    {
        var input = Enumerable.Range(0, 2000).Select(id => new CustomLightBudgetCandidate(
            id, id, true, true, true, 1, false, false, false)).ToList();
        var workspace = new CustomLightBudgetWorkspace();
        var direct = new HashSet<int>(); var volume = new HashSet<int>(); var shadows = new HashSet<int>();
        for (int iteration = 0; iteration < 5; iteration++)
            CustomLightBudgetSelector.SelectUnique(input, 48, 12, 12, direct, volume, shadows, workspace);
        long before = GC.GetAllocatedBytesForCurrentThread();
        CustomLightBudgetSelector.SelectUnique(input, 48, 12, 12, direct, volume, shadows, workspace);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
