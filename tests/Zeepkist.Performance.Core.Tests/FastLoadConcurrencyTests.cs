using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class FastLoadConcurrencyTests
{
    [Fact]
    public async Task SharedWorkersBoundConcurrencyAndPreserveCallerOrdering()
    {
        var workers = new FastLoadWorkers(8);
        using var entered = new CountdownEvent(2);
        using var release = new ManualResetEventSlim();
        int active = 0, peak = 0;
        var gate = new object();
        Task<int>[] tasks = Enumerable.Range(0, 8).Select(i => workers.RunAsync(() =>
        {
            lock (gate) { active++; peak = Math.Max(peak, active); }
            if (i < 2) entered.Signal();
            try { if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); return i; }
            finally { lock (gate) active--; }
        }, CancellationToken.None)).ToArray();
        try { Assert.True(entered.Wait(TimeSpan.FromSeconds(5))); Assert.Equal(2, peak); }
        finally { release.Set(); }
        Assert.Equal(Enumerable.Range(0, 8), await Task.WhenAll(tasks));
        Assert.Equal(2, peak);
    }

    [Fact]
    public async Task CancellationAndExceptionsReleaseWorkerCapacity()
    {
        var workers = new FastLoadWorkers(1);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<int> first = workers.RunAsync(() =>
        { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); return 1; }, CancellationToken.None);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            using var cancellation = new CancellationTokenSource();
            Task<int> queued = workers.RunAsync<int>(() => throw new Exception("Must not run"), cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        }
        finally { release.Set(); }
        Assert.Equal(1, await first);
        await Assert.ThrowsAsync<InvalidOperationException>(() => workers.RunAsync<int>(() => throw new InvalidOperationException(), CancellationToken.None));
        Assert.Equal(7, await workers.RunAsync(() => 7, CancellationToken.None));
    }

    [Fact]
    public void SharedBudgetDoesNotResetBetweenStagesInOneFrame()
    {
        var budget = new FastLoadFrameBudget();
        Assert.False(budget.IsExpired(1, 100));
        Assert.False(budget.IsExpired(1, 102));
        Assert.False(budget.IsExpired(1, 125));
        Assert.False(budget.IsExpired(1, 149));
        Assert.True(budget.IsExpired(1, 150));
        Assert.True(budget.IsExpired(1, 160));
        Assert.False(budget.IsExpired(2, 200));
    }

    [Fact]
    public void ConcurrentStagesContributeOnlyTheirOwnCompletedWork()
    {
        var progress = new FastLoadProgressTracker();
        Assert.Equal(.03f, progress.Report(FastLoadStage.Adventure, 60, 120), 3);
        Assert.Equal(.05f, progress.Report(FastLoadStage.Cosmetics, 1, 2), 3);
        Assert.Equal(.05f, progress.Report(FastLoadStage.Adventure, 10, 120), 3);
        foreach (FastLoadStage stage in Enum.GetValues(typeof(FastLoadStage))) progress.Report(stage, 1, 1);
        Assert.Equal(1f, progress.Target, 3);
    }

    [Theory]
    [InlineData("Adventure", 24, 120)]
    [InlineData("Sehr lange Übersetzung für Abenteuer", 100000, int.MaxValue)]
    [InlineData("漢字\n字幕\r\n文字", 10000, 5000000)]
    [InlineData("e\u0301e\u0301e\u0301\u2028text", 0, 0)]
    public void LabelsKeepCountersAndRespectUnicodeAndSingleLine(string label, int current, int total)
    {
        string result = FastLoadLabel.Count(label, current, total);
        Assert.InRange(new StringInfo(result).LengthInTextElements, 0, 26);
        Assert.DoesNotContain('\n', result);
        Assert.DoesNotContain('\r', result);
        Assert.DoesNotContain('\u2028', result);
        if (total > 0) Assert.Contains('/', result);
    }

    public sealed class LevelFixture
    {
        public int jsonVersion = 3;
        public int[] blox = Array.Empty<int>();
    }

    [Fact]
    public void JsonParserPreservesFullPayloadDefaultsAndRecoverableErrors()
    {
        var valid = FastLoadJsonResult<LevelFixture>.Parse("{\"blox\":[1,2,3],\"unknown\":true}");
        Assert.False(valid.Failed);
        Assert.Equal(3, valid.Value.jsonVersion);
        Assert.Equal(new[] { 1, 2, 3 }, valid.Value.blox);
        Assert.Single(valid.Errors);
        Assert.True(FastLoadJsonResult<LevelFixture>.Parse("null").Failed);
        Assert.NotEmpty(FastLoadJsonResult<LevelFixture>.Parse("{broken").Errors);
    }
}
