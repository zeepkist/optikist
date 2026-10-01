using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
namespace ZeepCentraal.Optikist.Tests;
public sealed class StaticMeshPreparationTests
{
    private static StaticMeshGroupKey Key(int x, int material = 1)
        => new StaticMeshGroupKey(x, 0, material, 0, 0, "Untagged", default);
    private static StaticMeshSourceSnapshot Source(int index, int id, int count, int x = 0) => new StaticMeshSourceSnapshot
    {
        SourceIndex = index, RendererId = id, VertexCount = count, Key = Key(x),
        Transform = new NumericMatrix { M00 = 2, M11 = 3, M22 = 4, M33 = 1, M03 = 100, M13 = 10, M23 = 200 },
        Lightmap = new NumericVector4 { X = 0.5f, Y = 0.25f, Z = 0.1f, W = 0.2f },
        RealtimeLightmap = new NumericVector4 { X = 1, Y = 1, Z = 3, W = 4 },
    };
    [Fact]
    public void GroupsAndSourcesUseExistingDeterministicOrdering()
    {
        var input = new[] { Source(0, 30, 10, 1), Source(1, 20, 10, -1), Source(2, 10, 10, 1) };
        PreparedMeshGroup[] prepared = StaticMeshPreparation.Prepare(input, 2, 64, default);
        Assert.Equal(new[] { -1, 1 }, prepared.Select(group => group.Key.ChunkX));
        Assert.Equal(new[] { 2, 0 }, prepared[1].SourceIndices);
        Assert.Single(prepared[1].Partitions); Assert.Empty(prepared[0].Partitions);
        Assert.Equal(new[] { 30, 20, 10 }, input.Select(source => source.RendererId));
    }
    [Fact]
    public void PartitionsRetainVertexLimitAndSkipUndersizedRemainders()
    {
        var input = Enumerable.Range(0, 5).Select(i => Source(i, i, 20000)).ToArray();
        StaticMeshPartition[] partitions = StaticMeshPreparation.Prepare(input, 3, 64, default)[0].Partitions;
        StaticMeshPartition partition = Assert.Single(partitions);
        Assert.Equal(0, partition.StartIndex); Assert.Equal(3, partition.Count); Assert.Equal(60000, partition.VertexCount);
        input[2].VertexCount = 60001;
        Assert.Empty(StaticMeshPreparation.Prepare(input, 3, 64, default)[0].Partitions);
    }
    [Fact]
    public void RelativeTransformsKeepRotationScaleAndLightmapOffsets()
    {
        StaticMeshSourceSnapshot source = Source(0, 1, 10, -2);
        PreparedMeshGroup group = StaticMeshPreparation.Prepare(new[] { source }, 2, 64, default)[0];
        NumericMatrix matrix = group.Transforms[0];
        Assert.Equal(196, matrix.M03); Assert.Equal(10, matrix.M13); Assert.Equal(168, matrix.M23);
        Assert.Equal(2, matrix.M00); Assert.Equal(3, matrix.M11); Assert.Equal(4, matrix.M22); Assert.Equal(1, matrix.M33);
        Assert.Equal(source.Lightmap, group.Lightmaps[0]); Assert.Equal(source.RealtimeLightmap, group.RealtimeLightmaps[0]);
        Assert.Equal(100, source.Transform.M03);
    }
    [Fact]
    public void RelativeTransformsMatchFullMatrixMultiplication()
    {
        var random = new Random(110);
        for (int test = 0; test < 1000; test++)
        {
            float[] values = Enumerable.Range(0, 16).Select(i => (float)random.Next(-100, 100)).ToArray();
            NumericMatrix matrix = new NumericMatrix { M00=values[0], M01=values[1], M02=values[2], M03=values[3],
                M10=values[4], M11=values[5], M12=values[6], M13=values[7], M20=values[8], M21=values[9], M22=values[10], M23=values[11],
                M30=values[12], M31=values[13], M32=values[14], M33=values[15] };
            NumericMatrix relative = matrix.RelativeTo(32, 0, -96);
            float[] expected = new float[12];
            for (int row=0; row<3; row++)
                for (int column=0; column<4; column++) expected[row*4+column] = values[row*4+column] - new[] {32f,0f,-96f}[row]*values[12+column];
            Assert.Equal(expected, new[] {relative.M00,relative.M01,relative.M02,relative.M03,relative.M10,relative.M11,relative.M12,relative.M13,
                relative.M20,relative.M21,relative.M22,relative.M23});
        }
    }
    [Fact]
    public async Task WorkerPreparationMatchesSynchronousGroupingPartitioningAndTransforms()
    {
        var input = Enumerable.Range(0, 2000).Reverse().Select(i => Source(i, i, 1000 + i % 1000, i % 7 - 3)).ToArray();
        PreparedMeshGroup[] serial = StaticMeshPreparation.Prepare(input, 4, 64, default);
        var workers = new FastLoadWorkers(8);
        PreparedMeshGroup[] parallel = await workers.RunAsync(() => StaticMeshPreparation.Prepare(input, 4, 64, default), default);
        Assert.Equal(serial.Select(group => group.Key), parallel.Select(group => group.Key));
        for (int i=0; i<serial.Length; i++)
        {
            Assert.Equal(serial[i].SourceIndices, parallel[i].SourceIndices); Assert.Equal(serial[i].Partitions, parallel[i].Partitions);
            Assert.Equal(serial[i].Transforms, parallel[i].Transforms); Assert.Equal(serial[i].Lightmaps, parallel[i].Lightmaps);
        }
    }
    [Fact]
    public async Task CancellationDrainsStartedBoundedWorkBeforeFallback()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var workers = new FastLoadWorkers(2);
        Task<PreparedMeshGroup[]> work = workers.RunAsync(() => {
            entered.Set(); release.Wait();
            return StaticMeshPreparation.Prepare(new[] { Source(0, 1, 10) }, 2, 64, cancellation.Token);
        }, cancellation.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        cancellation.Cancel();
        Assert.False(work.IsCompleted);
        release.Set();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await work);
        Assert.True(work.IsCompleted);
    }
    [Fact]
    public void AllOpportunitySwitchesDefaultOnWithoutChangingParentDefaults()
    {
        var options = new PerformanceOptions();
        Assert.True(options.EnableFanScratch); Assert.True(options.EnableReceivedLevelBuilder);
        Assert.True(options.EnableMaterialLifetime); Assert.True(options.EnableMeshLodOptimization);
        Assert.True(options.EnableLightSelectionOptimization); Assert.True(options.EnableParticlePoolOptimization);
        Assert.True(options.EnableThumbnailOptimization); Assert.True(options.EnableSelectedLevelPreparation);
        Assert.True(options.EnableRemoteWheelJobs); Assert.True(options.EnableNumericalJobs); Assert.True(options.EnableThreadedMeshPreparation);
        Assert.False(options.EnableStaticLevelMeshCombining); Assert.False(options.EnableDynamicOcclusionCulling);
    }
}
