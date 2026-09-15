using System;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class UpscalingBenchmarkTests
{
    [Fact]
    public void AllModesAndCancellationRestoreExactOriginalSettingsOnce()
    {
        var calls = new System.Collections.Generic.List<(Upscaler, UpscalingQuality, bool)>();
        var lease = new UpscalingBenchmarkSettingsLease(Upscaler.Fsr31, UpscalingQuality.Balanced, true,
            (backend, quality, reference) => calls.Add((backend, quality, reference)));
        for (int i = 0; i < 7; i++) lease.Apply(i);
        Assert.Equal((Upscaler.Off, UpscalingQuality.Balanced, false), calls[0]);
        for (int quality = 0; quality < 3; quality++)
        {
            Assert.Equal((Upscaler.Fsr31, (UpscalingQuality)quality, true), calls[1 + quality * 2]);
            Assert.Equal((Upscaler.Fsr31, (UpscalingQuality)quality, false), calls[2 + quality * 2]);
        }
        lease.Dispose(); lease.Dispose();
        Assert.Equal(8, calls.Count);
        Assert.Equal((Upscaler.Fsr31, UpscalingQuality.Balanced, true), calls[7]);
        Assert.Throws<ObjectDisposedException>(() => lease.Apply(0));
    }
    [Fact]
    public void InvalidModesDoNotChangeSettings()
    {
        int calls = 0;
        using var lease = new UpscalingBenchmarkSettingsLease(Upscaler.Off, UpscalingQuality.Quality, false, (_, _, _) => calls++);
        Assert.Throws<ArgumentOutOfRangeException>(() => lease.Apply(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => lease.Apply(7));
        Assert.Equal(0, calls);
    }
    [Fact]
    public void FpsUsesTotalTimeNotMeanInstantaneousFps()
    {
        var samples = new UpscalingBenchmarkSamples();
        samples.Add(5, 2, 3); samples.Add(15, 4, 5);
        Assert.Equal(100, samples.FramesPerSecond);
        Assert.Equal(10, samples.MeanMilliseconds);
        Assert.Equal(3, samples.MeanGpuMilliseconds);
        Assert.Equal(4, samples.MeanCpuMilliseconds);
        Assert.Equal(15, samples.Percentile(.95));
    }
    [Fact]
    public void UnavailableGpuTimingIsNotReportedAsZeroCost()
    {
        var samples = new UpscalingBenchmarkSamples();
        samples.Add(10, double.NaN, double.PositiveInfinity);
        samples.Add(10, 0, -1);
        Assert.Equal(0, samples.GpuCount); Assert.Equal(0, samples.CpuCount);
        Assert.Equal(2, samples.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => samples.Add(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => samples.Add(double.NaN));
        Assert.Equal(2, samples.Count);
    }
    [Fact]
    public void PercentilesAreBoundedAndDoNotMutateSampling()
    {
        var samples = new UpscalingBenchmarkSamples();
        Assert.Equal(0, samples.Percentile(.99));
        samples.Add(20); samples.Add(10); samples.Add(30);
        Assert.Equal(10, samples.Percentile(0)); Assert.Equal(30, samples.Percentile(1));
        Assert.Equal(20, samples.Percentile(.5)); Assert.Equal(3, samples.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => samples.Percentile(1.1));
    }
    [Fact]
    public void SampleStorageIsBounded()
    {
        var samples = new UpscalingBenchmarkSamples();
        for (int i = 0; i < 60000; i++) samples.Add(1);
        Assert.Throws<InvalidOperationException>(() => samples.Add(1));
    }
}
