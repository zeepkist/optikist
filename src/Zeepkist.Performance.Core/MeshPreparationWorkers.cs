using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZeepCentraal.Optikist;

public sealed class MeshPreparationWorkers
{
    private readonly SemaphoreSlim _slots;
    public MeshPreparationWorkers(int processorCount)
        => _slots = new SemaphoreSlim(Math.Min(2, Math.Max(1, processorCount - 1)));

    public async Task<T> RunAsync<T>(Func<T> work, CancellationToken token)
    {
        await _slots.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(work, token).ConfigureAwait(false); }
        finally { _slots.Release(); }
    }
}
