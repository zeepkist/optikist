using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[Collection("Runtime patches")]
public sealed class ReflectionCapturePipelineTests
{
    [Fact]
    public void DisabledSceneCleanupInvalidatesOldRoomsAndReleasesCapacity()
    {
        var room = new Bounds { size = new Vector3(10, 10, 10) };
        try
        {
            for (int i = 0; i < 16; i++) ReflectionVolumeApi.Register(room);
            ReflectionVolumeApi.Clear();
            Assert.False(ReflectionVolumeApi.TryGet(default, out _));
            using var next = ReflectionVolumeApi.Register(room);
            Assert.True(ReflectionVolumeApi.TryGet(default, out _));
        }
        finally { ReflectionVolumeApi.Clear(); }
    }

    [Fact]
    public void RepeatedShutdownDrainsWithoutPublishingAnOldCapture()
    {
        var original = new Texture();
        var display = new ReflectionProbe { customBakedTexture = original };
        var pipeline = new ReflectionCapturePipeline(display);
        var worker = Worker(pipeline);
        pipeline.Begin(default, ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 0);
        pipeline.Retire();
        ReflectionCapturePipeline.Shutdown();
        ReflectionCapturePipeline.Shutdown();
        Assert.False(ReflectionCapturePipeline.Drain());
        Assert.False(worker.Target!.Destroyed);
        worker.Finished = true;
        Assert.True(ReflectionCapturePipeline.Drain());
        Assert.True(worker.Target.Destroyed);
        Assert.Same(original, display.customBakedTexture);
    }

    [Fact]
    public void InvalidationDrainsTheOldBackWithoutSwappingOrReallocating()
    {
        var display = new ReflectionProbe();
        var pipeline = new ReflectionCapturePipeline(display);
        var worker = Worker(pipeline);
        Assert.True(pipeline.Matches(display));
        Assert.False(pipeline.Matches(new ReflectionProbe()));
        pipeline.Begin(default, ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 0);
        worker.Finished = true;
        Assert.True(pipeline.Poll(1));
        var front = display.customBakedTexture;
        worker.Finished = false;
        pipeline.Begin(new Vector3(1, 0, 0), ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 2);
        var back = worker.Target;
        pipeline.Invalidate();
        Assert.False(pipeline.Poll(3));
        Assert.True(pipeline.Pending);
        worker.Finished = true;
        Assert.False(pipeline.Poll(4));
        Assert.False(pipeline.Pending);
        Assert.Same(front, display.customBakedTexture);
        pipeline.Begin(new Vector3(2, 0, 0), ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 5);
        Assert.Same(back, worker.Target);
        Assert.True(pipeline.Poll(6));
        Assert.Equal(2, display.transform.position.x);
        display.resolution *= 2;
        Assert.False(pipeline.Matches(display));
        pipeline.Retire();
    }

    private static ReflectionProbe Worker(ReflectionCapturePipeline pipeline) =>
        (ReflectionProbe)typeof(ReflectionCapturePipeline).GetField("_capture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pipeline)!;
    [Fact]
    public void MissingWorkerNeverPublishesUnfinishedTextureAndRestoresVanilla()
    {
        var original = new Texture(); var display = new ReflectionProbe { mode = ReflectionProbeMode.Realtime, customBakedTexture = original };
        display.transform.position = new Vector3(7, 8, 9);
        var pipeline = new ReflectionCapturePipeline(display); var worker = Worker(pipeline);
        pipeline.Begin(new Vector3(20, 30, 40), ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 0);
        var unfinished = worker.Target!;
        typeof(ReflectionCapturePipeline).GetField("_capture", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pipeline, null);
        Assert.False(pipeline.Poll(0.1)); Assert.True(pipeline.Aborted); Assert.False(pipeline.Pending);
        Assert.Same(original, display.customBakedTexture); Assert.Equal(ReflectionProbeMode.Realtime, display.mode);
        Assert.Equal(7, display.transform.position.x); Assert.True(unfinished.Destroyed);
        Assert.True(worker.gameObject.Destroyed);
        pipeline.Retire(); Assert.Same(original, display.customBakedTexture);
    }
    [Fact]
    public void PublishesOnlyFinishedBufferAndRetiresPendingTexturesSafely()
    {
        var original = new Texture();
        var display = new ReflectionProbe { mode = ReflectionProbeMode.Realtime, customBakedTexture = original };
        var pipeline = new ReflectionCapturePipeline(display); var worker = Worker(pipeline);
        pipeline.Begin(new Vector3(10, 20, 30), ReflectionProbeTimeSlicingMode.AllFacesAtOnce, 0);
        var first = worker.Target!;
        pipeline.Begin(new Vector3(40, 0, 0), ReflectionProbeTimeSlicingMode.NoTimeSlicing, 0.1);
        Assert.Equal(1, worker.RenderCalls); Assert.False(pipeline.Poll(0.1)); Assert.Same(original, display.customBakedTexture);
        worker.Finished = true; Assert.True(pipeline.Poll(0.15));
        Assert.Same(first, display.customBakedTexture); Assert.Equal(10, display.transform.position.x);
        Assert.Equal(ReflectionProbeMode.Custom, display.mode);
        worker.Finished = false; pipeline.Begin(new Vector3(40, 0, 0), ReflectionProbeTimeSlicingMode.NoTimeSlicing, 1);
        var second = worker.Target!; Assert.NotSame(first, second);
        pipeline.ObserveVanillaSize(new Vector3(50, 60, 70));
        pipeline.Retire(); Assert.Same(original, display.customBakedTexture); Assert.Equal(ReflectionProbeMode.Realtime, display.mode);
        Assert.Equal(50, display.size.x); Assert.Equal(60, display.size.y); Assert.Equal(70, display.size.z);
        Assert.False(first.Destroyed); Assert.False(second.Destroyed);
        worker.Finished = true; ReflectionCapturePipeline.PollRetired();
        Assert.True(first.Destroyed); Assert.True(second.Destroyed); Assert.True(worker.gameObject.Destroyed);
        Assert.Same(original, display.customBakedTexture);
    }
}
