using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReflectionPublicationTests
{
    [Theory]
    [InlineData(true, 10, 10, false, true)]
    [InlineData(true, 10, 11, false, true)]
    [InlineData(true, 10, 12, false, false)]
    [InlineData(true, 10, 18, true, true)]
    [InlineData(false, 10, 10, true, false)]
    [InlineData(true, int.MaxValue, int.MinValue, false, true)]
    public void ProxyGeometryStopsAfterFaceRendering(bool pending, int start, int frame, bool individual, bool expected)
        => Assert.Equal(expected, ReflectionCapturePolicy.NeedsCaptureGeometry(pending, start, frame, individual));
    [Fact]
    public void PendingCaptureCannotOverwritePublishedTextureOrOrigin()
    {
        var state = new ReflectionPublication();
        Assert.True(state.Begin(1, 2, 3, 0)); Assert.False(state.Begin(8, 8, 8, 0.1));
        Assert.False(state.Complete(false, 0.1)); Assert.Equal(-1, state.Front);
        Assert.True(state.Complete(true, 0.15)); Assert.Equal(150, state.LatencyMs, 6);
        Assert.Equal(1, state.X); Assert.Equal(0, state.Front);
        Assert.True(state.Begin(4, 5, 6, 1)); Assert.Equal(1, state.X); Assert.Equal(1, state.Back);
        Assert.True(state.Complete(true, 1.2)); Assert.Equal(4, state.X); Assert.Equal(1, state.Front);
        Assert.False(state.Complete(true, 2));
    }
    [Fact]
    public void LowLatencyRequiresFreshUniqueGpuSamplesAndRecoversAfterSpike()
    {
        var budget = new ReflectionLatencyBudget();
        for (int index = 0; index < 50; index++) budget.Observe(1, 5, 8, 0);
        Assert.False(budget.AllowsImmediateCapture(0));
        for (ulong index = 2; index <= 31; index++) budget.Observe(index, 5, 8, 0.1);
        Assert.True(budget.AllowsImmediateCapture(0.2)); Assert.False(budget.AllowsImmediateCapture(0.5));
        budget.Observe(32, 9, 8, 0.6); Assert.False(budget.AllowsImmediateCapture(0.6));
        for (ulong index = 33; index < 70; index++) budget.Observe(index, 5, 8, 1);
        Assert.False(budget.AllowsImmediateCapture(1));
        for (ulong index = 70; index < 100; index++) budget.Observe(index, 5, 8, 3);
        Assert.True(budget.AllowsImmediateCapture(3));
        budget.Observe(100, double.NaN, 8, 3); Assert.False(budget.AllowsImmediateCapture(3));
    }
    [Fact]
    public void InvalidBudgetAndTimingGapRequireFreshHistory()
    {
        var budget = new ReflectionLatencyBudget();
        for (ulong index = 1; index <= 30; index++) budget.Observe(index, 5, 8, 0);
        Assert.True(budget.AllowsImmediateCapture(0));
        budget.Observe(31, 5, double.NaN, 0); Assert.False(budget.AllowsImmediateCapture(0));
        for (ulong index = 32; index <= 61; index++) budget.Observe(index, 5, 8, 0.1);
        Assert.True(budget.AllowsImmediateCapture(0.1));
        budget.Observe(62, 5, 8, 1); Assert.False(budget.AllowsImmediateCapture(1));
    }
}
