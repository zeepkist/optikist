using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public sealed class BoundedObjectPool<T>
    where T : class
{
    private readonly Stack<T> _items;
    private readonly Func<T> _factory;

    public BoundedObjectPool(Func<T> factory, int capacity)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Capacity = Math.Max(0, capacity);
        _items = new Stack<T>(Capacity);
    }

    public int Capacity { get; }
    public int Count => _items.Count;

    public T Rent() => _items.Count == 0 ? _factory() : _items.Pop();

    public bool Return(T item)
    {
        if (item == null || _items.Count >= Capacity)
            return false;

        _items.Push(item);
        return true;
    }

    public void Clear() => _items.Clear();
}
