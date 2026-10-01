using System;
using System.Collections.Generic;
using System.Threading;
namespace ZeepCentraal.Optikist;

public struct NumericVector4 { public float X, Y, Z, W; }
public struct NumericMatrix
{
    public float M00, M01, M02, M03, M10, M11, M12, M13, M20, M21, M22, M23, M30, M31, M32, M33;
    public NumericMatrix RelativeTo(float x, float y, float z)
    {
        var result = this;
        result.M00 -= x * M30; result.M01 -= x * M31; result.M02 -= x * M32; result.M03 -= x * M33;
        result.M10 -= y * M30; result.M11 -= y * M31; result.M12 -= y * M32; result.M13 -= y * M33;
        result.M20 -= z * M30; result.M21 -= z * M31; result.M22 -= z * M32; result.M23 -= z * M33;
        return result;
    }
}
public struct StaticMeshSourceSnapshot
{
    public int SourceIndex, RendererId, MeshId, VertexCount;
    public StaticMeshGroupKey Key;
    public NumericMatrix Transform;
    public NumericVector4 Lightmap, RealtimeLightmap;
}
public sealed class PreparedMeshGroup
{
    public StaticMeshGroupKey Key;
    public int[] SourceIndices = Array.Empty<int>();
    public NumericMatrix[] Transforms = Array.Empty<NumericMatrix>();
    public NumericVector4[] Lightmaps = Array.Empty<NumericVector4>(), RealtimeLightmaps = Array.Empty<NumericVector4>();
    public StaticMeshPartition[] Partitions = Array.Empty<StaticMeshPartition>();
}
public static class StaticMeshPreparation
{
    public static PreparedMeshGroup[] Prepare(StaticMeshSourceSnapshot[] sources, int minimumRenderers, int chunkSize, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var groups = new Dictionary<StaticMeshGroupKey, List<int>>();
        for (int index = 0; index < sources.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            StaticMeshGroupKey key = sources[index].Key;
            if (!groups.TryGetValue(key, out List<int> group))
            { group = new List<int>(); groups.Add(key, group); }
            group.Add(index);
        }
        Comparison<int> compareSources = (left, right) => sources[left].RendererId.CompareTo(sources[right].RendererId);
        var keys = new List<StaticMeshGroupKey>(groups.Keys);
        keys.Sort();
        var result = new PreparedMeshGroup[keys.Count];
        var candidates = new List<StaticMeshPartitionCandidate>();
        var partitions = new List<StaticMeshPartition>();
        for (int groupIndex = 0; groupIndex < keys.Count; groupIndex++)
        {
            token.ThrowIfCancellationRequested();
            StaticMeshGroupKey key = keys[groupIndex];
            List<int> group = groups[key];
            group.Sort(compareSources);
            var prepared = new PreparedMeshGroup {
                Key = key, SourceIndices = new int[group.Count], Transforms = new NumericMatrix[group.Count],
                Lightmaps = new NumericVector4[group.Count], RealtimeLightmaps = new NumericVector4[group.Count] };
            float x = (key.ChunkX + 0.5f) * chunkSize, z = (key.ChunkZ + 0.5f) * chunkSize;
            candidates.Clear();
            for (int i = 0; i < group.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                StaticMeshSourceSnapshot source = sources[group[i]];
                prepared.SourceIndices[i] = source.SourceIndex;
                prepared.Transforms[i] = source.Transform.RelativeTo(x, 0, z);
                prepared.Lightmaps[i] = source.Lightmap; prepared.RealtimeLightmaps[i] = source.RealtimeLightmap;
                candidates.Add(new StaticMeshPartitionCandidate(source.RendererId, source.VertexCount));
            }
            StaticMeshPartitioner.Partition(candidates, minimumRenderers, StaticMeshChunkPolicy.MaximumVertices, partitions);
            prepared.Partitions = partitions.ToArray();
            result[groupIndex] = prepared;
        }
        token.ThrowIfCancellationRequested();
        return result;
    }
}
