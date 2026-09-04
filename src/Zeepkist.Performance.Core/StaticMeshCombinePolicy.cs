using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public static class StaticMeshChunkPolicy
{
    public const int MaximumVertices = 60_000;
    private static readonly int[] ChunkSizes = { 32, 64, 128, 256 };

    public static int NormalizeChunkSize(int value)
    {
        int closest = ChunkSizes[0];
        long closestDistance = Math.Abs((long)value - closest);
        for (int index = 1; index < ChunkSizes.Length; index++)
        {
            long distance = Math.Abs((long)value - ChunkSizes[index]);
            if (distance < closestDistance)
            {
                closest = ChunkSizes[index];
                closestDistance = distance;
            }
        }
        return closest;
    }

    public static bool IsAcceptedChunkSize(int value)
        => value == 32 || value == 64 || value == 128 || value == 256;

    public static int Coordinate(float position, int chunkSize)
        => (int)Math.Floor(position / NormalizeChunkSize(chunkSize));
}

public readonly struct StaticMeshBlockEligibilityInput
{
    public StaticMeshBlockEligibilityInput(
        bool gameplayScene,
        bool editor,
        bool specialBlock,
        bool dynamicPlacement,
        bool logicBlock,
        bool logicDoorTarget,
        bool forbiddenComponent,
        bool unsafeBehaviour,
        bool geometrySwitchingLod,
        bool rendererFailure,
        bool ambiguousPhysicsMaterial)
    {
        GameplayScene = gameplayScene;
        Editor = editor;
        SpecialBlock = specialBlock;
        DynamicPlacement = dynamicPlacement;
        LogicBlock = logicBlock;
        LogicDoorTarget = logicDoorTarget;
        ForbiddenComponent = forbiddenComponent;
        UnsafeBehaviour = unsafeBehaviour;
        GeometrySwitchingLod = geometrySwitchingLod;
        RendererFailure = rendererFailure;
        AmbiguousPhysicsMaterial = ambiguousPhysicsMaterial;
    }

    public bool GameplayScene { get; }
    public bool Editor { get; }
    public bool SpecialBlock { get; }
    public bool DynamicPlacement { get; }
    public bool LogicBlock { get; }
    public bool LogicDoorTarget { get; }
    public bool ForbiddenComponent { get; }
    public bool UnsafeBehaviour { get; }
    public bool GeometrySwitchingLod { get; }
    public bool RendererFailure { get; }
    public bool AmbiguousPhysicsMaterial { get; }
}

public readonly struct StaticMeshRendererEligibilityInput
{
    public StaticMeshRendererEligibilityInput(
        bool meshRenderer,
        bool active,
        bool enabled,
        bool forceRenderingOff,
        bool readableMesh,
        bool oneSubMesh,
        bool oneMaterial,
        bool opaqueOrCutout,
        bool propertyBlock,
        bool forbiddenMaterial,
        bool finiteTransform,
        bool mirroredTransform,
        bool withinChunk)
    {
        MeshRenderer = meshRenderer;
        Active = active;
        Enabled = enabled;
        ForceRenderingOff = forceRenderingOff;
        ReadableMesh = readableMesh;
        OneSubMesh = oneSubMesh;
        OneMaterial = oneMaterial;
        OpaqueOrCutout = opaqueOrCutout;
        PropertyBlock = propertyBlock;
        ForbiddenMaterial = forbiddenMaterial;
        FiniteTransform = finiteTransform;
        MirroredTransform = mirroredTransform;
        WithinChunk = withinChunk;
    }

    public bool MeshRenderer { get; }
    public bool Active { get; }
    public bool Enabled { get; }
    public bool ForceRenderingOff { get; }
    public bool ReadableMesh { get; }
    public bool OneSubMesh { get; }
    public bool OneMaterial { get; }
    public bool OpaqueOrCutout { get; }
    public bool PropertyBlock { get; }
    public bool ForbiddenMaterial { get; }
    public bool FiniteTransform { get; }
    public bool MirroredTransform { get; }
    public bool WithinChunk { get; }
}

public static class StaticMeshEligibility
{
    public static bool IsBlockEligible(in StaticMeshBlockEligibilityInput input)
        => input.GameplayScene &&
           !input.Editor &&
           !input.SpecialBlock &&
           !input.DynamicPlacement &&
           !input.LogicBlock &&
           !input.LogicDoorTarget &&
           !input.ForbiddenComponent &&
           !input.UnsafeBehaviour &&
           !input.GeometrySwitchingLod &&
           !input.RendererFailure &&
           !input.AmbiguousPhysicsMaterial;

    public static bool IsRendererEligible(in StaticMeshRendererEligibilityInput input)
        => input.MeshRenderer &&
           input.Active &&
           input.Enabled &&
           !input.ForceRenderingOff &&
           input.ReadableMesh &&
           input.OneSubMesh &&
           input.OneMaterial &&
           input.OpaqueOrCutout &&
           !input.PropertyBlock &&
           !input.ForbiddenMaterial &&
           input.FiniteTransform &&
           !input.MirroredTransform &&
           input.WithinChunk;
}

public readonly struct StaticMeshRenderStateKey : IEquatable<StaticMeshRenderStateKey>, IComparable<StaticMeshRenderStateKey>
{
    public StaticMeshRenderStateKey(
        int shadowMode,
        bool receiveShadows,
        bool onlyShadowLod,
        bool dontDoubleShadow,
        bool alwaysDoubleShadow,
        int lightProbeUsage,
        int reflectionProbeUsage,
        int probeAnchorId,
        int proxyVolumeId,
        int lightmapIndex,
        int realtimeLightmapIndex,
        int sortingLayerId,
        int sortingOrder,
        int motionVectorMode,
        bool allowOcclusion,
        int rendererPriority,
        uint renderingLayerMask,
        int rayTracingMode,
        bool staticShadowCaster)
    {
        ShadowMode = shadowMode;
        ReceiveShadows = receiveShadows;
        OnlyShadowLod = onlyShadowLod;
        DontDoubleShadow = dontDoubleShadow;
        AlwaysDoubleShadow = alwaysDoubleShadow;
        LightProbeUsage = lightProbeUsage;
        ReflectionProbeUsage = reflectionProbeUsage;
        ProbeAnchorId = probeAnchorId;
        ProxyVolumeId = proxyVolumeId;
        LightmapIndex = lightmapIndex;
        RealtimeLightmapIndex = realtimeLightmapIndex;
        SortingLayerId = sortingLayerId;
        SortingOrder = sortingOrder;
        MotionVectorMode = motionVectorMode;
        AllowOcclusion = allowOcclusion;
        RendererPriority = rendererPriority;
        RenderingLayerMask = renderingLayerMask;
        RayTracingMode = rayTracingMode;
        StaticShadowCaster = staticShadowCaster;
    }

    public int ShadowMode { get; }
    public bool ReceiveShadows { get; }
    public bool OnlyShadowLod { get; }
    public bool DontDoubleShadow { get; }
    public bool AlwaysDoubleShadow { get; }
    public int LightProbeUsage { get; }
    public int ReflectionProbeUsage { get; }
    public int ProbeAnchorId { get; }
    public int ProxyVolumeId { get; }
    public int LightmapIndex { get; }
    public int RealtimeLightmapIndex { get; }
    public int SortingLayerId { get; }
    public int SortingOrder { get; }
    public int MotionVectorMode { get; }
    public bool AllowOcclusion { get; }
    public int RendererPriority { get; }
    public uint RenderingLayerMask { get; }
    public int RayTracingMode { get; }
    public bool StaticShadowCaster { get; }

    public bool Equals(StaticMeshRenderStateKey other)
        => ShadowMode == other.ShadowMode &&
           ReceiveShadows == other.ReceiveShadows &&
           OnlyShadowLod == other.OnlyShadowLod &&
           DontDoubleShadow == other.DontDoubleShadow &&
           AlwaysDoubleShadow == other.AlwaysDoubleShadow &&
           LightProbeUsage == other.LightProbeUsage &&
           ReflectionProbeUsage == other.ReflectionProbeUsage &&
           ProbeAnchorId == other.ProbeAnchorId &&
           ProxyVolumeId == other.ProxyVolumeId &&
           LightmapIndex == other.LightmapIndex &&
           RealtimeLightmapIndex == other.RealtimeLightmapIndex &&
           SortingLayerId == other.SortingLayerId &&
           SortingOrder == other.SortingOrder &&
           MotionVectorMode == other.MotionVectorMode &&
           AllowOcclusion == other.AllowOcclusion &&
           RendererPriority == other.RendererPriority &&
           RenderingLayerMask == other.RenderingLayerMask &&
           RayTracingMode == other.RayTracingMode &&
           StaticShadowCaster == other.StaticShadowCaster;

    public override bool Equals(object? obj) => obj is StaticMeshRenderStateKey other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = ShadowMode;
            hash = (hash * 397) ^ ReceiveShadows.GetHashCode();
            hash = (hash * 397) ^ OnlyShadowLod.GetHashCode();
            hash = (hash * 397) ^ DontDoubleShadow.GetHashCode();
            hash = (hash * 397) ^ AlwaysDoubleShadow.GetHashCode();
            hash = (hash * 397) ^ LightProbeUsage;
            hash = (hash * 397) ^ ReflectionProbeUsage;
            hash = (hash * 397) ^ ProbeAnchorId;
            hash = (hash * 397) ^ ProxyVolumeId;
            hash = (hash * 397) ^ LightmapIndex;
            hash = (hash * 397) ^ RealtimeLightmapIndex;
            hash = (hash * 397) ^ SortingLayerId;
            hash = (hash * 397) ^ SortingOrder;
            hash = (hash * 397) ^ MotionVectorMode;
            hash = (hash * 397) ^ AllowOcclusion.GetHashCode();
            hash = (hash * 397) ^ RendererPriority;
            hash = (hash * 397) ^ (int)RenderingLayerMask;
            hash = (hash * 397) ^ RayTracingMode;
            return (hash * 397) ^ StaticShadowCaster.GetHashCode();
        }
    }

    public int CompareTo(StaticMeshRenderStateKey other)
    {
        int result = ShadowMode.CompareTo(other.ShadowMode);
        if (result != 0) return result;
        result = ReceiveShadows.CompareTo(other.ReceiveShadows);
        if (result != 0) return result;
        result = OnlyShadowLod.CompareTo(other.OnlyShadowLod);
        if (result != 0) return result;
        result = DontDoubleShadow.CompareTo(other.DontDoubleShadow);
        if (result != 0) return result;
        result = AlwaysDoubleShadow.CompareTo(other.AlwaysDoubleShadow);
        if (result != 0) return result;
        result = LightProbeUsage.CompareTo(other.LightProbeUsage);
        if (result != 0) return result;
        result = ReflectionProbeUsage.CompareTo(other.ReflectionProbeUsage);
        if (result != 0) return result;
        result = ProbeAnchorId.CompareTo(other.ProbeAnchorId);
        if (result != 0) return result;
        result = ProxyVolumeId.CompareTo(other.ProxyVolumeId);
        if (result != 0) return result;
        result = LightmapIndex.CompareTo(other.LightmapIndex);
        if (result != 0) return result;
        result = RealtimeLightmapIndex.CompareTo(other.RealtimeLightmapIndex);
        if (result != 0) return result;
        result = SortingLayerId.CompareTo(other.SortingLayerId);
        if (result != 0) return result;
        result = SortingOrder.CompareTo(other.SortingOrder);
        if (result != 0) return result;
        result = MotionVectorMode.CompareTo(other.MotionVectorMode);
        if (result != 0) return result;
        result = AllowOcclusion.CompareTo(other.AllowOcclusion);
        if (result != 0) return result;
        result = RendererPriority.CompareTo(other.RendererPriority);
        if (result != 0) return result;
        result = RenderingLayerMask.CompareTo(other.RenderingLayerMask);
        if (result != 0) return result;
        result = RayTracingMode.CompareTo(other.RayTracingMode);
        return result != 0 ? result : StaticShadowCaster.CompareTo(other.StaticShadowCaster);
    }
}

public readonly struct StaticMeshGroupKey : IEquatable<StaticMeshGroupKey>, IComparable<StaticMeshGroupKey>
{
    public StaticMeshGroupKey(
        int chunkX,
        int chunkZ,
        int materialId,
        int physicsMaterialId,
        int layer,
        string tag,
        StaticMeshRenderStateKey renderState)
    {
        ChunkX = chunkX;
        ChunkZ = chunkZ;
        MaterialId = materialId;
        PhysicsMaterialId = physicsMaterialId;
        Layer = layer;
        Tag = tag ?? string.Empty;
        RenderState = renderState;
    }

    public int ChunkX { get; }
    public int ChunkZ { get; }
    public int MaterialId { get; }
    public int PhysicsMaterialId { get; }
    public int Layer { get; }
    public string Tag { get; }
    public StaticMeshRenderStateKey RenderState { get; }

    public bool Equals(StaticMeshGroupKey other)
        => ChunkX == other.ChunkX &&
           ChunkZ == other.ChunkZ &&
           MaterialId == other.MaterialId &&
           PhysicsMaterialId == other.PhysicsMaterialId &&
           Layer == other.Layer &&
           string.Equals(Tag, other.Tag, StringComparison.Ordinal) &&
           RenderState.Equals(other.RenderState);

    public override bool Equals(object? obj) => obj is StaticMeshGroupKey other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = ChunkX;
            hash = (hash * 397) ^ ChunkZ;
            hash = (hash * 397) ^ MaterialId;
            hash = (hash * 397) ^ PhysicsMaterialId;
            hash = (hash * 397) ^ Layer;
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Tag);
            return (hash * 397) ^ RenderState.GetHashCode();
        }
    }

    public int CompareTo(StaticMeshGroupKey other)
    {
        int result = ChunkX.CompareTo(other.ChunkX);
        if (result != 0) return result;
        result = ChunkZ.CompareTo(other.ChunkZ);
        if (result != 0) return result;
        result = MaterialId.CompareTo(other.MaterialId);
        if (result != 0) return result;
        result = PhysicsMaterialId.CompareTo(other.PhysicsMaterialId);
        if (result != 0) return result;
        result = Layer.CompareTo(other.Layer);
        if (result != 0) return result;
        result = string.Compare(Tag, other.Tag, StringComparison.Ordinal);
        return result != 0 ? result : RenderState.CompareTo(other.RenderState);
    }
}

public readonly struct StaticMeshPartitionCandidate
{
    public StaticMeshPartitionCandidate(int instanceId, int vertexCount)
    {
        InstanceId = instanceId;
        VertexCount = vertexCount;
    }

    public int InstanceId { get; }
    public int VertexCount { get; }
}

public readonly struct StaticMeshPartition
{
    public StaticMeshPartition(int startIndex, int count, int vertexCount)
    {
        StartIndex = startIndex;
        Count = count;
        VertexCount = vertexCount;
    }

    public int StartIndex { get; }
    public int Count { get; }
    public int VertexCount { get; }
}

public static class StaticMeshPartitioner
{
    public static void Partition(
        IReadOnlyList<StaticMeshPartitionCandidate> candidates,
        int minimumRenderers,
        int maximumVertices,
        IList<StaticMeshPartition> output)
    {
        output.Clear();
        minimumRenderers = Math.Max(2, minimumRenderers);
        maximumVertices = Math.Max(1, maximumVertices);
        int start = -1;
        int count = 0;
        int vertices = 0;
        for (int index = 0; index < candidates.Count; index++)
        {
            int candidateVertices = candidates[index].VertexCount;
            if (candidateVertices <= 0 || candidateVertices > maximumVertices)
            {
                AddPartition(output, start, count, vertices, minimumRenderers);
                start = -1;
                count = 0;
                vertices = 0;
                continue;
            }
            if (count != 0 && candidateVertices > maximumVertices - vertices)
            {
                AddPartition(output, start, count, vertices, minimumRenderers);
                start = index;
                count = 0;
                vertices = 0;
            }
            if (start < 0)
                start = index;
            count++;
            vertices += candidateVertices;
        }
        AddPartition(output, start, count, vertices, minimumRenderers);
    }

    private static void AddPartition(
        IList<StaticMeshPartition> output,
        int start,
        int count,
        int vertices,
        int minimumRenderers)
    {
        if (start >= 0 && count >= minimumRenderers)
            output.Add(new StaticMeshPartition(start, count, vertices));
    }
}

public static class StaticMeshNativeBatchingPolicy
{
    public static bool ShouldSuppress(
        bool pluginEnabled,
        bool optionEnabled,
        bool moduleValidated,
        bool gameplayScene)
        => pluginEnabled && optionEnabled && moduleValidated && gameplayScene;
}
