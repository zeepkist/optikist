using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

public sealed class IndexedFifo<T>
{
    private readonly Queue<T> _queue = new Queue<T>();
    public int Count => _queue.Count;
    public void Add(T item) => _queue.Enqueue(item);
    public T Peek(int index)
    {
        if (index != 0) throw new ArgumentOutOfRangeException(nameof(index));
        return _queue.Peek();
    }
    public void RemoveAt(int index)
    {
        if (index != 0) throw new ArgumentOutOfRangeException(nameof(index));
        _queue.Dequeue();
    }
    public void Clear() => _queue.Clear();
    public void Capture(List<T> source)
    {
        _queue.Clear();
        foreach (T item in source) _queue.Enqueue(item);
        source.Clear();
    }
    public void Restore(List<T> destination)
    {
        destination.Clear();
        foreach (T item in _queue) destination.Add(item);
        _queue.Clear();
    }
}

public sealed class ParticleWarmupBudget
{
    public const int MaximumPerEmitter = 10;
    public const double Milliseconds = 2;
    private readonly Dictionary<int, int> _counts = new Dictionary<int, int>();
    private int _frame = -1;
    private double _start;
    public void Begin(int frame, double now)
    {
        if (_frame == frame) return;
        _frame = frame;
        _start = now;
        _counts.Clear();
    }
    public bool TryTake(int id, double now)
    {
        if (now - _start >= Milliseconds) return false;
        _counts.TryGetValue(id, out int count);
        if (count >= MaximumPerEmitter) return false;
        _counts[id] = count + 1;
        return true;
    }
}
