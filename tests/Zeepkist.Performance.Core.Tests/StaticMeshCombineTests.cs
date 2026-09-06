using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class StaticMeshCombineTests
{
    [Fact]
    public void StaticMeshCombiningDefaultsOffWithConservativeSettings()
    {
        var options = new PerformanceOptions();

        Assert.False(options.EnableStaticLevelMeshCombining);
        Assert.Equal(64, options.StaticMeshCombineChunkSize);
        Assert.Equal(50, options.StaticMeshCombineBuildBudgetMs);
        Assert.Equal(4, options.StaticMeshCombineMinRenderers);
    }

    [Theory]
    [InlineData(1, 32)]
    [InlineData(int.MinValue, 32)]
    [InlineData(31, 32)]
    [InlineData(48, 32)]
    [InlineData(49, 64)]
    [InlineData(95, 64)]
    [InlineData(96, 64)]
    [InlineData(97, 128)]
    [InlineData(191, 128)]
    [InlineData(192, 128)]
    [InlineData(193, 256)]
    [InlineData(999, 256)]
    [InlineData(int.MaxValue, 256)]
    public void ChunkSizeNormalizationUsesNearestSupportedValue(int requested, int expected)
        => Assert.Equal(expected, StaticMeshChunkPolicy.NormalizeChunkSize(requested));

    [Fact]
    public void StaticMeshOptionsClampBudgetsAndMinimumGroupSize()
    {
        var options = new PerformanceOptions
        {
            StaticMeshCombineChunkSize = 100,
            StaticMeshCombineBuildBudgetMs = 100,
            StaticMeshCombineMinRenderers = 1,
        };

        options.Normalize();

        Assert.Equal(128, options.StaticMeshCombineChunkSize);
        Assert.Equal(50, options.StaticMeshCombineBuildBudgetMs);
        Assert.Equal(2, options.StaticMeshCombineMinRenderers);

        options.StaticMeshCombineBuildBudgetMs = -10;
        options.StaticMeshCombineMinRenderers = 100;
        options.Normalize();

        Assert.Equal(1, options.StaticMeshCombineBuildBudgetMs);
        Assert.Equal(64, options.StaticMeshCombineMinRenderers);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(63.999f, 0)]
    [InlineData(64f, 1)]
    [InlineData(-0.001f, -1)]
    [InlineData(-64f, -1)]
    [InlineData(-64.001f, -2)]
    public void ChunkCoordinatesFloorAcrossNegativeWorldSpace(float position, int expected)
        => Assert.Equal(expected, StaticMeshChunkPolicy.Coordinate(position, 64));

    [Fact]
    public void EligibleStaticBlockRequiresEverySafetyGate()
    {
        Assert.True(StaticMeshEligibility.IsBlockEligible(BlockInput()));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(gameplayScene: false)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(editor: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(specialBlock: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(dynamicPlacement: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(logicBlock: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(logicDoorTarget: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(forbiddenComponent: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(unsafeBehaviour: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(geometrySwitchingLod: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(rendererFailure: true)));
        Assert.False(StaticMeshEligibility.IsBlockEligible(BlockInput(ambiguousPhysicsMaterial: true)));
    }

    [Fact]
    public void EligibleRendererRequiresEverySafetyGate()
    {
        Assert.True(StaticMeshEligibility.IsRendererEligible(RendererInput()));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(meshRenderer: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(active: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(enabled: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(forceRenderingOff: true)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(readableMesh: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(oneSubMesh: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(oneMaterial: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(opaqueOrCutout: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(propertyBlock: true)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(forbiddenMaterial: true)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(finiteTransform: false)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(mirroredTransform: true)));
        Assert.False(StaticMeshEligibility.IsRendererEligible(RendererInput(withinChunk: false)));
    }

    [Fact]
    public void GroupKeyIncludesMaterialPhysicsLayerTagAndRendererState()
    {
        StaticMeshGroupKey baseline = GroupKey();

        Assert.Equal(baseline, GroupKey());
        Assert.NotEqual(baseline, GroupKey(materialId: 11));
        Assert.NotEqual(baseline, GroupKey(physicsMaterialId: 21));
        Assert.NotEqual(baseline, GroupKey(layer: 9));
        Assert.NotEqual(baseline, GroupKey(tag: "Different"));
        Assert.NotEqual(baseline, GroupKey(lightmapIndex: 5));
        Assert.NotEqual(baseline, GroupKey(reflectionProbeUsage: 2));
        Assert.NotEqual(baseline, GroupKey(shadowMode: 1));
    }

    [Fact]
    public void GroupOrderingIsDeterministicAcrossEveryKeyTier()
    {
        var keys = new List<StaticMeshGroupKey>
        {
            GroupKey(chunkX: 1),
            GroupKey(tag: "Z"),
            GroupKey(materialId: 11),
            GroupKey(chunkZ: -1),
            GroupKey(),
        };

        keys.Sort();

        Assert.Equal(-1, keys[0].ChunkZ);
        Assert.Equal(10, keys[1].MaterialId);
        Assert.Equal("Level", keys[1].Tag);
        Assert.Equal("Z", keys[2].Tag);
        Assert.Equal(11, keys[3].MaterialId);
        Assert.Equal(1, keys[4].ChunkX);
    }

    [Fact]
    public void PartitionerRespectsVertexLimitAndMinimumRendererCount()
    {
        var candidates = new[]
        {
            new StaticMeshPartitionCandidate(1, 20_000),
            new StaticMeshPartitionCandidate(2, 20_000),
            new StaticMeshPartitionCandidate(3, 20_000),
            new StaticMeshPartitionCandidate(4, 30_001),
            new StaticMeshPartitionCandidate(5, 29_999),
        };
        var output = new List<StaticMeshPartition>();

        StaticMeshPartitioner.Partition(candidates, 2, StaticMeshChunkPolicy.MaximumVertices, output);

        Assert.Equal(2, output.Count);
        Assert.Equal((0, 3, 60_000), (output[0].StartIndex, output[0].Count, output[0].VertexCount));
        Assert.Equal((3, 2, 60_000), (output[1].StartIndex, output[1].Count, output[1].VertexCount));
        Assert.All(output, partition => Assert.InRange(partition.VertexCount, 1, StaticMeshChunkPolicy.MaximumVertices));
    }

    [Fact]
    public void PartitionerSkipsOversizedAndUndersizedRuns()
    {
        var candidates = new[]
        {
            new StaticMeshPartitionCandidate(1, 1_000),
            new StaticMeshPartitionCandidate(2, 70_000),
            new StaticMeshPartitionCandidate(3, 20_000),
            new StaticMeshPartitionCandidate(4, 20_000),
            new StaticMeshPartitionCandidate(5, 20_000),
        };
        var output = new List<StaticMeshPartition>();

        StaticMeshPartitioner.Partition(candidates, 3, StaticMeshChunkPolicy.MaximumVertices, output);

        StaticMeshPartition partition = Assert.Single(output);
        Assert.Equal(2, partition.StartIndex);
        Assert.Equal(3, partition.Count);
        Assert.Equal(60_000, partition.VertexCount);
    }

    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    public void NativeBatchingSuppressionRequiresEveryGuard(
        bool pluginEnabled,
        bool optionEnabled,
        bool moduleValidated,
        bool gameplayScene,
        bool expected)
        => Assert.Equal(expected, StaticMeshNativeBatchingPolicy.ShouldSuppress(
            pluginEnabled,
            optionEnabled,
            moduleValidated,
            gameplayScene));

    private static StaticMeshBlockEligibilityInput BlockInput(
        bool gameplayScene = true,
        bool editor = false,
        bool specialBlock = false,
        bool dynamicPlacement = false,
        bool logicBlock = false,
        bool logicDoorTarget = false,
        bool forbiddenComponent = false,
        bool unsafeBehaviour = false,
        bool geometrySwitchingLod = false,
        bool rendererFailure = false,
        bool ambiguousPhysicsMaterial = false)
        => new StaticMeshBlockEligibilityInput(
            gameplayScene,
            editor,
            specialBlock,
            dynamicPlacement,
            logicBlock,
            logicDoorTarget,
            forbiddenComponent,
            unsafeBehaviour,
            geometrySwitchingLod,
            rendererFailure,
            ambiguousPhysicsMaterial);

    private static StaticMeshRendererEligibilityInput RendererInput(
        bool meshRenderer = true,
        bool active = true,
        bool enabled = true,
        bool forceRenderingOff = false,
        bool readableMesh = true,
        bool oneSubMesh = true,
        bool oneMaterial = true,
        bool opaqueOrCutout = true,
        bool propertyBlock = false,
        bool forbiddenMaterial = false,
        bool finiteTransform = true,
        bool mirroredTransform = false,
        bool withinChunk = true)
        => new StaticMeshRendererEligibilityInput(
            meshRenderer,
            active,
            enabled,
            forceRenderingOff,
            readableMesh,
            oneSubMesh,
            oneMaterial,
            opaqueOrCutout,
            propertyBlock,
            forbiddenMaterial,
            finiteTransform,
            mirroredTransform,
            withinChunk);

    private static StaticMeshGroupKey GroupKey(
        int chunkX = 0,
        int chunkZ = 0,
        int materialId = 10,
        int physicsMaterialId = 20,
        int layer = 8,
        string tag = "Level",
        int shadowMode = 2,
        int reflectionProbeUsage = 1,
        int lightmapIndex = 4)
        => new StaticMeshGroupKey(
            chunkX,
            chunkZ,
            materialId,
            physicsMaterialId,
            layer,
            tag,
            new StaticMeshRenderStateKey(
                shadowMode,
                true,
                true,
                false,
                false,
                1,
                reflectionProbeUsage,
                30,
                40,
                lightmapIndex,
                -1,
                50,
                60,
                1,
                true,
                70,
                0xffffffff,
                2,
                true));
}
