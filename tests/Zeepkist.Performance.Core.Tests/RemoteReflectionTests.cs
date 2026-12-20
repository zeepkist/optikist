using UnityEngine;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[Collection("Runtime patches")]
public sealed class RemoteReflectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FilterRemoteMeshesAndRestoreOnDisable(bool show)
    {
        bool active = PerformanceRuntime.Active;
        bool previous = PerformanceRuntime.Options.ShowOtherPlayerReflections;
        var car = new MeshRenderer();
        car.gameObject.layer = 9;
        var driver = new SkinnedMeshRenderer();
        driver.gameObject.layer = 10;
        var horn = new MeshRenderer();
        var name = new MeshRenderer { ParentName = new DisplayPlayerName() };
        var physics = new MeshRenderer();
        physics.gameObject.Collider = new Collider();
        var ghost = new NetworkedZeepkistGhost
        {
            Renderers = new Renderer[] { car, driver, horn, name, physics }
        };

        try
        {
            PerformanceRuntime.Active = true;
            PerformanceRuntime.Options.ShowOtherPlayerReflections = show;
            RemoteReflectionLayers.Refresh();
            RemoteReflectionLayers.Apply(ghost);
            RemoteReflectionLayers.Apply(ghost);
            foreach (var renderer in ghost.Renderers)
            {
                int bit = 1 << renderer.gameObject.layer;
                Assert.NotEqual(0, 0x8e3f37 & bit); // V18 main camera
                foreach (int mask in new[] { 0x896017, 0x8f6017 }) // V18 realtime probes
                    Assert.Equal(renderer == physics || (show && renderer != name), (mask & bit) != 0);
            }
            Assert.Equal(0, physics.gameObject.layer);
            RemoteReflectionLayers.Restore();
            Assert.Equal(9, car.gameObject.layer);
            Assert.Equal(10, driver.gameObject.layer);
            Assert.Equal(0, horn.gameObject.layer);
            Assert.Equal(0, name.gameObject.layer);

            PerformanceRuntime.Active = false;
            RemoteReflectionLayers.Refresh();
            RemoteReflectionLayers.Apply(ghost);
            Assert.Equal(0, name.gameObject.layer);
            Assert.Equal(9, car.gameObject.layer);
        }
        finally
        {
            RemoteReflectionLayers.Restore();
            PerformanceRuntime.Options.ShowOtherPlayerReflections = previous;
            PerformanceRuntime.Active = active;
        }
    }
}
