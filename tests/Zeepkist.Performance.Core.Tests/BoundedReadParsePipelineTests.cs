using System;
using System.Linq;
using System.Threading;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class BoundedReadParsePipelineTests
{
    [Fact]
    public void EmptyMissSetDoesNotReadOrParse()
    {
        var result = BoundedReadParsePipeline.Run<int, int, int>(Array.Empty<int>(),
            i => throw new InvalidOperationException("Unexpected reader"),
            (int i) => throw new InvalidOperationException("Unexpected parser"), 2, CancellationToken.None);
        Assert.Empty(result);
    }

    [Fact]
    public void ParsersOverlapButNeverExceedTwoAndCommitInOrder()
    {
        using var barrier = new Barrier(2);
        int active = 0, maximum = 0, reader = Environment.CurrentManagedThreadId;
        var result = BoundedReadParsePipeline.Run(Enumerable.Range(0, 20), item =>
        {
            Assert.Equal(reader, Environment.CurrentManagedThreadId);
            return item;
        }, item =>
        {
            int count = Interlocked.Increment(ref active);
            if (count == 2) Interlocked.Exchange(ref maximum, 2);
            Assert.InRange(count, 1, 2);
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            Interlocked.Decrement(ref active);
            return item * 2;
        }, 99, CancellationToken.None);
        Assert.Equal(2, maximum);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => i * 2), result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailuresDrainWorkersAndNextGenerationSucceeds(bool readerFails)
    {
        Assert.Throws<InvalidOperationException>(() => BoundedReadParsePipeline.Run(
            Enumerable.Range(0, 100), i => readerFails && i == 3 ? throw new Exception("read") : i,
            i => !readerFails && i == 3 ? throw new Exception("parse") : i, 2, CancellationToken.None));
        Assert.Equal(new[] { 1, 2 }, BoundedReadParsePipeline.Run(new[] { 1, 2 }, i => i,
            i => i, 2, CancellationToken.None));
    }

    [Fact]
    public async System.Threading.Tasks.Task ReaderUsesBoundedBackpressure()
    {
        using var release = new ManualResetEventSlim();
        using var full = new ManualResetEventSlim();
        int reads = 0;
        var task = System.Threading.Tasks.Task.Run(() => BoundedReadParsePipeline.Run(
            Enumerable.Range(0, 100), i =>
            {
                if (Interlocked.Increment(ref reads) == 5) full.Set();
                return i;
            }, i => { Assert.True(release.Wait(TimeSpan.FromSeconds(10))); return i; },
            2, CancellationToken.None));
        try
        {
            Assert.True(full.Wait(TimeSpan.FromSeconds(10)));
            // Two workers, two queued payloads, and one producer awaiting queue space.
            Assert.Equal(5, Volatile.Read(ref reads));
        }
        finally { release.Set(); }
        Assert.Equal(100, (await task).Count);
    }

    [Fact]
    public void CancellationDrainsBeforeReturning()
    {
        using var cancellation = new CancellationTokenSource();
        int active = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => BoundedReadParsePipeline.Run(
            Enumerable.Range(0, 100), i => i, i =>
            {
                Interlocked.Increment(ref active);
                cancellation.Cancel();
                Interlocked.Decrement(ref active);
                return i;
            }, 2, cancellation.Token));
        Assert.Equal(0, active);
    }
}
