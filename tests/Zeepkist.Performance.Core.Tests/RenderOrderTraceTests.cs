using ZeepCentraal.GateA.CameraDiagnostic;
using Xunit;

public sealed class RenderOrderTraceTests
{
    [Fact]
    public void CapturesNestedOrderAndWaitsUntilNextFrame()
    {
        var trace = new RenderOrderTrace();
        trace.Record(10, "PP-enter"); trace.Record(10, "PP-exit");
        trace.Record(10, "Hx-enter"); trace.Record(10, "HxCamera-enter");
        trace.Record(10, "HxCamera-exit"); trace.Record(10, "Hx-exit");
        Assert.Null(trace.Drain(10));
        var result = trace.Drain(11);
        Assert.Contains("PP-enter -> PP-exit -> Hx-enter -> HxCamera-enter -> HxCamera-exit -> Hx-exit", result);
        Assert.Contains("truncated=False", result);
        Assert.Null(trace.Drain(12));
    }
    [Fact]
    public void NeverMergesFramesAndThrottlesSamples()
    {
        var trace = new RenderOrderTrace();
        trace.Record(1, "first"); trace.Record(2, "wrong-frame");
        Assert.DoesNotContain("wrong-frame", trace.Drain(2));
        trace.Record(120, "too-early"); Assert.Null(trace.Drain(121));
        trace.Record(121, "next"); Assert.Contains("next", trace.Drain(122));
    }
    [Fact]
    public void BoundsEventsAndReportsTruncation()
    {
        var trace = new RenderOrderTrace();
        for (int i = 0; i < 100; i++) trace.Record(0, "event-" + i);
        var result = trace.Drain(1);
        Assert.Contains("truncated=True", result);
        Assert.Contains("event-63", result); Assert.DoesNotContain("event-64", result);
    }
    [Fact]
    public void BoundsSamplesAndResetAllowsNewScene()
    {
        var trace = new RenderOrderTrace();
        for (int i = 0; i < 16; i++)
        {
            trace.Record(i * 120, "event"); Assert.NotNull(trace.Drain(i * 120 + 1));
        }
        trace.Record(2000, "over-limit"); Assert.Null(trace.Drain(2001));
        trace.Reset(); trace.Record(2002, "new-scene");
        Assert.Contains("sample=1", trace.Drain(2003));
    }
    [Fact]
    public void ForcedDrainKeepsPartialEvidenceAndResetDropsOldState()
    {
        var trace = new RenderOrderTrace();
        trace.Record(1, "enter"); Assert.Contains("enter", trace.Drain(1, true));
        trace.Reset(); Assert.Null(trace.Drain(2, true));
        trace.Record(2, "throw:InvalidOperationException");
        Assert.Contains("throw:InvalidOperationException", trace.Drain(3));
    }
}
