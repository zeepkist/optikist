using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class GameplayMeasurementTests
{
    [Fact]
    public void OnePercentLowUsesMeanOfSlowestFramesAndExcludesUnavailableMetrics()
    {
        var samples = Enumerable.Repeat(10.0, 198).Concat(new[] { 20.0, 40.0, double.NaN, 0, -1, double.PositiveInfinity }).ToArray();
        var result = GameplayStatistics.Analyze(samples);
        Assert.Equal(200, result.Samples); Assert.Equal(10.2, result.MeanMs, 6);
        Assert.Equal(1000.0 / 30, result.OnePercentLowFps, 6); Assert.Equal(10, result.P99Ms);
        Assert.Equal(100, GameplayStatistics.Analyze(new[] { 10.0 }).OnePercentLowFps);
        Assert.True(double.IsNaN(GameplayStatistics.Analyze(Array.Empty<double>()).MeanFps));
        var zeroWait = GameplayStatistics.Analyze(new[] { 0.0, 0.0, double.NaN }, true);
        Assert.Equal(2, zeroWait.Samples); Assert.Equal(0, zeroWait.MeanMs);
    }
    [Fact]
    public void CsvUsesInvariantNumbersAndBlankForUnavailableCounters()
    {
        var sample = new GameplayFrameSample { Frame = 2, FrameMs = 16.5, CpuMs = double.NaN, GpuMs = double.NaN, MainThreadMs = double.NaN, GcBytes = 0, RotationW = 1,
            SsrInvocations = double.NaN, PlanarCaptures = 0, PlanarAgeMs = double.NaN, SsrFallbackReason = (double)ReflectionFallbackReason.UnsupportedCamera, PlanarFallbackReason = (double)ReflectionFallbackReason.NoSurfaces };
        using var writer = new StringWriter(CultureInfo.GetCultureInfo("fr-FR")); sample.WriteCsv(writer);
        var values = writer.ToString().TrimEnd().Split(',');
        Assert.Equal(GameplayFrameSample.CsvHeader.Split(',').Length, values.Length);
        Assert.Equal("16.5", values[3]); Assert.Equal("", values[4]); Assert.Equal("", values[5]);
        Assert.Equal("", values[6]); Assert.Equal("0", values[8]);
        Assert.Equal("", values[20]); Assert.Equal("0", values[21]); Assert.Equal("", values[22]);
        Assert.Equal("3", values[23]); Assert.Equal("7", values[24]);
    }
}
