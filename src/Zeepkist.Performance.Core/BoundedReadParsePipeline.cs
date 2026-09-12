using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZeepCentraal.Optikist;

public static class BoundedReadParsePipeline
{
    // Caller is the sole reader. Workers perform CPU-only parsing; no task per file.
    public static List<TResult> Run<TSource, TInput, TResult>(
        IEnumerable<TSource> sources, Func<TSource, TInput> read, Func<TInput, TResult> parse,
        int workers, CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var queue = new BlockingCollection<KeyValuePair<int, TInput>>(2);
        var results = new ConcurrentDictionary<int, TResult>();
        Task[] tasks = Array.Empty<Task>();
        void StartWorkers()
        {
            tasks = new Task[Math.Min(2, Math.Max(1, workers))];
            for (int index = 0; index < tasks.Length; index++)
                tasks[index] = Task.Run(() =>
                {
                    try
                    {
                        foreach (var job in queue.GetConsumingEnumerable(cancellation.Token))
                            results[job.Key] = parse(job.Value);
                    }
                    catch { cancellation.Cancel(); throw; }
                });
        }
        Exception? failure = null;
        try
        {
            int sequence = 0;
            foreach (TSource source in sources)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (tasks.Length == 0) StartWorkers();
                queue.Add(new KeyValuePair<int, TInput>(sequence++, read(source)), cancellation.Token);
            }
        }
        catch (Exception exception) { failure = exception; cancellation.Cancel(); }
        finally
        {
            queue.CompleteAdding();
            try { Task.WaitAll(tasks); }
            catch (Exception exception) { failure = exception; }
        }
        token.ThrowIfCancellationRequested();
        if (failure != null) throw new InvalidOperationException("Read/parse pipeline failed.", failure);
        return results.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();
    }
}
