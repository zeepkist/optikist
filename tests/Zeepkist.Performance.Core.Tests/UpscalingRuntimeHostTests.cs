using System;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class UpscalingRuntimeHostTests
{
    private sealed class Runtime : IUpscalingGameplayRuntime
    {
        public Upscaler Requested { get; set; }
        public UpscalingQuality Quality { get; set; }
        public bool Active => Requested == Upscaler.Fsr31 && Stops == 0;
        public string Status => "active fixture";
        public bool ShutdownComplete { get; set; }
        public int Ticks, Stops;
        public bool Fail, FailStop;
        public void Tick() { Ticks++; if (Fail) { Fail = false; throw new Exception("device fault"); } }
        public void BeginShutdown() { Stops++; Requested = Upscaler.Off; if (FailStop) throw new Exception("retirement fault"); }
    }
    [Theory]
    [InlineData(Upscaler.Off, "")]
    [InlineData(Upscaler.Dlss, "")]
    [InlineData(Upscaler.XeSS, "")]
    [InlineData(Upscaler.Fsr31, "DX12 unavailable")]
    [InlineData(Upscaler.Fsr31, "diagnostic owns camera")]
    public void UnsupportedAndOffNeverLoadGpu(Upscaler backend, string reason)
    {
        int loads = 0;
        var host = new UpscalingRuntimeHost(() => { loads++; return new Runtime(); });
        for (int i = 0; i < 3; i++) host.Tick(backend, UpscalingQuality.Quality, reason);
        Assert.Equal(0, loads); Assert.False(host.Active);
    }
    [Fact]
    public void QualityAndOffReuseOwnerWithoutSilentBackendSubstitution()
    {
        var runtime = new Runtime(); int loads = 0;
        var host = new UpscalingRuntimeHost(() => { loads++; return runtime; });
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.True(host.Active);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Performance, "");
        Assert.Equal(UpscalingQuality.Performance, runtime.Quality);
        host.Tick(Upscaler.Dlss, UpscalingQuality.Balanced, "SDK unavailable");
        Assert.Equal(Upscaler.Off, runtime.Requested); Assert.False(host.Active);
        Assert.Equal("SDK unavailable", host.Status);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Balanced, "");
        Assert.True(host.Active); Assert.Equal(1, loads);
    }
    [Fact]
    public void InitializationFailureIsLatchedUntilRestart()
    {
        int loads = 0;
        var host = new UpscalingRuntimeHost(() => { loads++; throw new Exception("bundle missing"); });
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        host.Tick(Upscaler.Off, UpscalingQuality.Quality, "");
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.Equal(1, loads); Assert.Contains("restart", host.Status);
    }
    [Fact]
    public void FailureStopsSubmissionAndRetainsOwner()
    {
        var runtime = new Runtime { Fail = true };
        var host = new UpscalingRuntimeHost(() => runtime);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.Equal(1, runtime.Stops); Assert.False(host.Active);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.Equal(Upscaler.Off, runtime.Requested); Assert.Equal(2, runtime.Ticks);
    }
    [Fact]
    public void ShutdownPumpsDeferredRetirementAndCannotReactivate()
    {
        var runtime = new Runtime();
        var host = new UpscalingRuntimeHost(() => runtime);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        host.BeginShutdown(); host.BeginShutdown();
        Assert.Equal(1, runtime.Stops); Assert.False(host.ShutdownComplete);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.False(host.Active); Assert.Equal(2, runtime.Ticks);
        runtime.ShutdownComplete = true;
        Assert.True(host.ShutdownComplete);
    }
    [Fact]
    public void RetirementFailureIsNotCompletionAndDoesNotKeepSubmitting()
    {
        var runtime = new Runtime { FailStop = true };
        var host = new UpscalingRuntimeHost(() => runtime);
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        host.BeginShutdown();
        runtime.ShutdownComplete = true;
        host.Tick(Upscaler.Fsr31, UpscalingQuality.Quality, "");
        Assert.False(host.ShutdownComplete); Assert.False(host.Active);
        Assert.Equal(1, runtime.Ticks); Assert.Contains("retained", host.Status);
    }
    [Fact]
    public void InvalidQualityAndBackendCannotAllocate()
    {
        var host = new UpscalingRuntimeHost(() => throw new Exception("must not load"));
        host.Tick(Upscaler.Fsr31, (UpscalingQuality)99, "");
        Assert.Equal("Unknown quality", host.Status);
        host.Tick((Upscaler)99, UpscalingQuality.Quality, "");
        Assert.Equal("Unknown upscaler", host.Status);
        host.BeginShutdown(); Assert.True(host.ShutdownComplete);
    }
}
