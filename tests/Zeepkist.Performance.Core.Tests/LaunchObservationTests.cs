using System;
using System.IO;
using System.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class LaunchObservationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "OptikistObservations-" + Guid.NewGuid().ToString("N"));
    public LaunchObservationTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BootRouteIgnoresLateUiChanges(bool ready)
    {
        var route = new BootUiRoute();
        Assert.False(route.Decided);
        Assert.True(route.TryDecide(true, ready));
        Assert.Equal(ready, route.Consolidated);
        Assert.True(route.Decided);
        Assert.True(route.TryDecide(true, !ready));
        Assert.Equal(ready, route.Consolidated);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void RouteWaitsOnlyForRequiredPreloads(bool initiallyReady, bool readyAtHandoff)
    {
        var route = new BootUiRoute();
        Assert.False(route.TryDecide(false, initiallyReady));
        Assert.False(route.Decided);
        Assert.False(route.TryDecide(false, readyAtHandoff));
        Assert.False(route.Decided);
        Assert.True(route.TryDecide(true, readyAtHandoff));
        Assert.True(route.Decided);
        Assert.Equal(readyAtHandoff, route.Consolidated);
    }

    [Fact]
    public void WorkMeasurementsExcludeInactiveAndInvalidSamples()
    {
        var work = new LaunchWorkTotals();
        work.Observe(false, 100);
        work.Observe(true, 2);
        work.Observe(true, 3);
        work.Observe(true, double.NaN);
        work.Observe(true, -1);
        work.Observe(false, 200);
        Assert.Equal(2, work.Count);
        Assert.Equal(5, work.TotalMilliseconds);
        Assert.Equal(3, work.MaximumMilliseconds);
    }

    [Fact]
    public void SharedIndexIsObservedOnceAndRefreshDetectsReplacement()
    {
        File.WriteAllText(Path.Combine(_root, "a.zeeplevel"), "a");
        File.WriteAllText(Path.Combine(_root, "b.zeeplevel"), "bb");
        var observations = new LaunchFileObservations();
        var files = new DirectoryInfo(_root).GetFiles("*.zeeplevel");
        var first = observations.Observe(files[0]);
        observations.Observe(files[1]);
        Assert.Equal(1, observations.IndexObservations);
        File.WriteAllText(Path.Combine(_root, "indexdata.zeepindex"), "index");
        Assert.False(first.Equals(observations.Observe(files[0], true)));
        Assert.Equal(2, observations.IndexObservations);
        Assert.True(new LaunchFileObservations().Observe(files[1]).IndexExists);
    }

    [Fact]
    public void ObservedLookupMatchesFileLookupAndDetectsChangedFiles()
    {
        string path = Path.Combine(_root, "level.zeeplevel");
        File.WriteAllText(path, "original");
        var file = new FileInfo(path);
        var cache = MetadataCache.Empty("mvid");
        var observations = new LaunchFileObservations();
        var fingerprint = observations.Observe(file);
        Assert.True(cache.Capture(MetadataCache.NormalizePath(path), fingerprint, new RawLevelMetadata { UID = "uid" }));
        Assert.True(cache.TryGet(path, fingerprint, out var observed));
        Assert.True(cache.TryGet(file, out var direct));
        Assert.Equal(direct.UID, observed.UID);
        File.AppendAllText(path, "changed");
        Assert.False(cache.TryGet(path, observations.Observe(file, true), out _));
        File.Delete(path);
        Assert.Throws<FileNotFoundException>(() => observations.Observe(file, true));
    }

    [Fact]
    public void TypedDiscoveryPreservesPathDiscoveryOrder()
    {
        foreach (string directory in new[] { "z", "a", "nested/child" })
        {
            Directory.CreateDirectory(Path.Combine(_root, directory));
            foreach (string name in new[] { "b", "a" }) File.WriteAllText(Path.Combine(_root, directory, name + ".zeeplevel"), "x");
        }
        Assert.Equal(Directory.GetFiles(_root, "*.zeeplevel", SearchOption.AllDirectories),
            new DirectoryInfo(_root).GetFiles("*.zeeplevel", SearchOption.AllDirectories).Select(file => file.FullName));
    }

    [Fact]
    public void WorkshopObservedFingerprintStillInvalidatesOnMetadataChange()
    {
        var cache = MetadataCache.Empty("mvid");
        var fingerprint = MetadataCache.CreateWorkshopFingerprint(_root);
        Assert.True(cache.CaptureWorkshop(fingerprint, new WorkshopMetadata { ItemId = 1, Name = "item" }));
        Assert.True(cache.TryGetWorkshop(1, fingerprint, out _));
        File.WriteAllText(Path.Combine(_root, "metadata.json"), "changed");
        Assert.False(cache.TryGetWorkshop(1, MetadataCache.CreateWorkshopFingerprint(_root), out _));
    }
}
