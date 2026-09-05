using System.Collections.Generic;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class FastLoadRowsTests
{
    private readonly FastLoadRows _rows = new FastLoadRows();
    private readonly List<string> _output = new List<string>();

    private void Report(FastLoadStage stage, int current, int total, bool complete = false)
        => _rows.Report(new FastLoadProgressEvent(complete ? FastLoadProgressEventKind.StageCompleted :
            FastLoadProgressEventKind.ItemCompleted, stage, current, total,
            FastLoadLabel.Count(stage == FastLoadStage.CatalogAcquisition ? "Workshop" : stage.ToString(), current, total)));

    [Fact]
    public void CompletionIsNeverPresentedEvenInSameFrame()
    {
        Report(FastLoadStage.Adventure, 24, 120);
        _rows.Present(50, _output);
        Assert.Equal(new[] { "Adventure (24/120)" }, _output);
        Report(FastLoadStage.Adventure, 120, 120);
        _rows.Present(50, _output);
        Assert.Empty(_output);
        _rows.Present(51, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void ExplicitCompletionWithoutFinalCounterRetiresRow()
    {
        Report(FastLoadStage.Adventure, 24, 120);
        _rows.Report(new FastLoadProgressEvent(FastLoadProgressEventKind.StageCompleted,
            FastLoadStage.Adventure, 0, 120, "Adventure (Completed)"));
        _rows.Present(1, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void ParallelRowsStayOrderedThenImmediatelyReturnToOneRow()
    {
        Report(FastLoadStage.Adventure, 24, 120);
        Report(FastLoadStage.CatalogAcquisition, 480, 706);
        _rows.Present(1, _output);
        Assert.Equal(new[] { "Workshop (480/706)", "Adventure (24/120)" }, _output);
        Report(FastLoadStage.Adventure, 120, 120);
        _rows.Present(2, _output);
        Assert.Equal(new[] { "Workshop (480/706)" }, _output);
    }

    [Fact]
    public void PendingRowsDoNotInventProgress()
    {
        Report(FastLoadStage.Steam, 2, 7);
        _rows.Present(1, _output);
        _rows.Present(100, _output);
        Assert.Equal(new[] { "Steam (2/7)" }, _output);
    }

    [Fact]
    public void FallbackAndResetRemoveOldStages()
    {
        Report(FastLoadStage.Adventure, 1, 120);
        _rows.Report(new FastLoadProgressEvent(FastLoadProgressEventKind.Fallback,
            FastLoadStage.Discovery, 0, 0, "Failed catalog — detailed diagnostic"));
        _rows.Present(1, _output);
        Assert.Equal(new[] { "Standard loading" }, _output);
        _rows.Reset();
        _rows.Present(2, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void SerialSuccessorIsSoleLabel()
    {
        Report(FastLoadStage.Discovery, 1, 1);
        Report(FastLoadStage.StartupData, 0, 10);
        _rows.Present(1, _output);
        Assert.Single(_output);
    }

    [Fact]
    public void RemovingRowsDoesNotRemoveOverallProgress()
    {
        var progress = new FastLoadProgressTracker();
        progress.Report(FastLoadStage.Adventure, 120, 120);
        float target = progress.Target;
        Report(FastLoadStage.Adventure, 120, 120);
        _rows.Present(1, _output);
        Assert.Empty(_output);
        Assert.Equal(target, progress.Target);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(120, 120)]
    [InlineData(121, 120)]
    public void EmptyOrFinishedCountersNeverProduceLabels(int current, int total)
    {
        Assert.Empty(FastLoadLabel.Count("Adventure", current, total));
        Report(FastLoadStage.Adventure, current, total);
        _rows.Present(1, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void ZeroWorkStageStartDoesNotFlash()
    {
        _rows.Report(new FastLoadProgressEvent(FastLoadProgressEventKind.StageStarted,
            FastLoadStage.Replays, 0, 0, "No replays to load"));
        _rows.Present(1, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void CompletedSubphaseCanResumeWithFreshWork()
    {
        Report(FastLoadStage.CatalogAcquisition, 706, 706);
        _rows.Present(1, _output);
        Assert.Empty(_output);
        Report(FastLoadStage.CatalogAcquisition, 1, 4937);
        _rows.Present(2, _output);
        Assert.Equal(new[] { "Workshop (1/4937)" }, _output);
    }

    [Fact]
    public void CompactCountersRetireWithoutCompletionText()
    {
        Report(FastLoadStage.CatalogAcquisition, 10000, 25000);
        _rows.Present(1, _output);
        Assert.Equal(new[] { "Workshop (10k/25k)" }, _output);
        Report(FastLoadStage.CatalogAcquisition, 25000, 25000);
        _rows.Present(2, _output);
        Assert.Empty(_output);
    }

    [Fact]
    public void StageLabelsOmitDiagnosticProse()
    {
        Assert.Equal("Discovery", FastLoadText.StageLabel(FastLoadStage.Discovery,
            "Discovering local and Workshop files"));
        Assert.Equal("Adventure (24/120)", FastLoadText.StageLabel(FastLoadStage.Adventure,
            FastLoadLabel.Count("Adventure", 24, 120)));
        Assert.Empty(FastLoadText.StageLabel(FastLoadStage.Adventure, string.Empty));
    }

    [Fact]
    public void RoundedStageWeightCannotRetireUnfinishedItemCounter()
    {
        int scaled = FastLoadProgressTracker.ScaleSegment(0, 400, 7813, 7814);
        Assert.Equal(400, scaled);
        _rows.Report(FastLoadText.ForRows(FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Cosmetics, scaled, 400, FastLoadLabel.Count("Cosmetics", 7813, 7814)));
        _rows.Present(1, _output);
        Assert.Equal(new[] { "Cosmetics (7813/7814)" }, _output);
        _rows.Report(FastLoadText.ForRows(FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Cosmetics, 400, 400, "Cosmetics ready"));
        _rows.Present(2, _output);
        Assert.Empty(_output);
    }
}
