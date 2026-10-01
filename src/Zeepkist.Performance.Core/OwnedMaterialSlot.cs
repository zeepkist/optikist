using System;

namespace ZeepCentraal.Optikist;

// Only the value produced by clone is owned; a supplied source never becomes owned.
public sealed class OwnedMaterialSlot<T> where T : class
{
    public T? Source { get; private set; }
    public T? Owned { get; private set; }

    public T Acquire(T source, Func<T, T> clone, Action<T, T> refresh, Action<T> retire)
    {
        if (ReferenceEquals(source, Owned)) return Owned!;
        if (ReferenceEquals(source, Source) && Owned != null)
        {
            refresh(Owned, source);
            return Owned;
        }
        T replacement = clone(source);
        T? previous = Owned;
        Source = source;
        Owned = replacement;
        if (previous != null) retire(previous);
        return replacement;
    }

    public void Release(Action<T> retire)
    {
        T? previous = Owned;
        Owned = null;
        Source = null;
        if (previous != null) retire(previous);
    }
}
