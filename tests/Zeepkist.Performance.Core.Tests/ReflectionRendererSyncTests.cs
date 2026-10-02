using UnityEngine;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReflectionRendererSyncTests
{
    [Fact]
    public void ReplacesSlotsCopiesIndexedOverridesAndClearsRemovedOverrides()
    {
        var first = new Material(); var second = new Material();
        var source = new Renderer { sharedMaterials = new[] { first, second } };
        var proxy = new Renderer(); var sync = new ReflectionRendererSync(); var block = new MaterialPropertyBlock();
        block.SetFloat(1, 5); source.SetPropertyBlock(block);
        block.SetFloat(1, 9); source.SetPropertyBlock(block, 1);
        sync.Synchronize(source, proxy);
        Assert.Equal(source.sharedMaterials, proxy.sharedMaterials);
        proxy.GetPropertyBlock(block); Assert.Equal(5, block.GetFloat(1));
        proxy.GetPropertyBlock(block, 1); Assert.Equal(9, block.GetFloat(1));
        source.sharedMaterials = new[] { second, first }; source.SetPropertyBlock(null, 1);
        sync.Synchronize(source, proxy);
        Assert.Equal(source.sharedMaterials, proxy.sharedMaterials);
        proxy.GetPropertyBlock(block, 1); Assert.True(block.isEmpty);
        source.sharedMaterials = new[] { first }; sync.Synchronize(source, proxy);
        Assert.Single(proxy.sharedMaterials);
    }

    [Fact]
    public void MeshRootAndCosmeticInvalidationRefreshBonesAndBlendShapes()
    {
        var source = new SkinnedMeshRenderer { sharedMesh = new Mesh { blendShapeCount = 2 }, rootBone = new Transform(), bones = new[] { new Transform() }, quality = SkinQuality.Bone4 };
        var proxy = new SkinnedMeshRenderer(); var sync = new ReflectionRendererSync();
        source.SetBlendShapeWeight(1, 75); sync.Synchronize(source, proxy);
        Assert.Same(source.bones, proxy.bones); Assert.Equal(75, proxy.GetBlendShapeWeight(1));
        source.bones = new[] { new Transform(), new Transform() }; sync.InvalidateLayout(); sync.Synchronize(source, proxy);
        Assert.Same(source.bones, proxy.bones); Assert.Equal(source.quality, proxy.quality);
        source.sharedMesh = new Mesh { blendShapeCount = 1 }; source.rootBone = new Transform(); sync.Synchronize(source, proxy);
        Assert.Same(source.sharedMesh, proxy.sharedMesh); Assert.Same(source.rootBone, proxy.rootBone);
    }
}
