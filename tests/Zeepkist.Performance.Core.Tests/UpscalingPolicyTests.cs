using System;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class UpscalingPolicyTests
{
    [Theory]
    [InlineData(.016, 1, 1, false)]
    [InlineData(.5, 625, 45, false)]
    [InlineData(.501, 0, 0, true)]
    [InlineData(.016, 626, 0, true)]
    [InlineData(.016, 0, 46, true)]
    [InlineData(-1, 0, 0, true)]
    [InlineData(0, -1, 0, true)]
    [InlineData(0, 0, -1, true)]
    [InlineData(double.NaN, 0, 0, true)]
    [InlineData(0, double.PositiveInfinity, 0, true)]
    [InlineData(0, 0, double.NaN, true)]
    public void CameraDiscontinuitiesDiscardHistory(double time, double distanceSquared, double angle, bool reset)
        => Assert.Equal(reset, UpscalingPolicy.IsCameraDiscontinuity(time, distanceSquared, angle));

    [Theory]
    [InlineData(UpscalingGraphicsApi.Direct3D11, UpscalingOwner.Optikist)]
    [InlineData(UpscalingGraphicsApi.Direct3D12, UpscalingOwner.Raykist)]
    public void ApiOwnershipIsFixed(UpscalingGraphicsApi api, UpscalingOwner owner)
        => Assert.Equal(owner, UpscalingPolicy.RequiredOwner(api));

    [Fact]
    public void UnsupportedApiHasNoOwner()
        => Assert.Throws<ArgumentOutOfRangeException>(() => UpscalingPolicy.RequiredOwner(UpscalingGraphicsApi.Unsupported));

    [Theory]
    [InlineData(Upscaler.XeSS, UpscalingGraphicsApi.Direct3D11, 0x10de, false)]
    [InlineData(Upscaler.XeSS, UpscalingGraphicsApi.Direct3D11, 0x8086, true)]
    [InlineData(Upscaler.XeSS, UpscalingGraphicsApi.Direct3D12, 0x10de, true)]
    [InlineData(Upscaler.Dlss, UpscalingGraphicsApi.Direct3D11, 0x1002, false)]
    [InlineData(Upscaler.Dlss, UpscalingGraphicsApi.Direct3D11, 0x10de, true)]
    [InlineData(Upscaler.Fsr31, UpscalingGraphicsApi.Direct3D11, 0x1002, true)]
    [InlineData(Upscaler.Off, UpscalingGraphicsApi.Direct3D11, 0x1002, false)]
    public void EligibilityDoesNotSubstituteBackends(Upscaler kind, UpscalingGraphicsApi api, int vendor, bool eligible)
        => Assert.Equal(eligible, UpscalingPolicy.EligibilityFailure(kind, api, vendor, true).Length == 0);

    [Fact]
    public void ComputeIsRequired()
        => Assert.NotEmpty(UpscalingPolicy.EligibilityFailure(Upscaler.Fsr31, UpscalingGraphicsApi.Direct3D11, 0x1002, false));

    [Fact]
    public void StableHistoryDoesNotReset()
    {
        var key = new UpscalingHistoryKey(42, 1, 1920, 1080, Upscaler.Fsr31, UpscalingQuality.Quality);
        Assert.Equal(UpscalingResetReason.None, key.Compare(key));
    }

    [Fact]
    public void HistoryChangesAccumulate()
    {
        var before = new UpscalingHistoryKey(42, 1, 1920, 1080, Upscaler.Fsr31, UpscalingQuality.Quality);
        var after = new UpscalingHistoryKey(43, 2, 1280, 720, Upscaler.Dlss, UpscalingQuality.Performance);
        Assert.Equal(UpscalingResetReason.CameraChanged | UpscalingResetReason.SceneChanged |
            UpscalingResetReason.ResolutionChanged | UpscalingResetReason.BackendChanged |
            UpscalingResetReason.QualityChanged, after.Compare(before));
    }

    [Fact]
    public void HaltonIsDeterministicAndCentredAfterOffset()
    {
        Assert.Equal(0.5f, UpscalingPolicy.Halton(1, 2));
        Assert.Equal(0.25f, UpscalingPolicy.Halton(2, 2));
        for (int sample = 1; sample <= 64; sample++)
        {
            Assert.InRange(UpscalingPolicy.Halton(sample, 2) - 0.5f, -0.5f, 0.5f);
            Assert.InRange(UpscalingPolicy.Halton(sample, 3) - 0.5f, -0.5f, 0.5f);
        }
    }
}
