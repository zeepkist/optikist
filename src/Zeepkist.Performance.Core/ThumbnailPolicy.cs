using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ZeepCentraal.Optikist;

public readonly struct ThumbnailFingerprint : IEquatable<ThumbnailFingerprint>
{
    public ThumbnailFingerprint(string path, long length, long modifiedTicks, bool exists)
    { Path = path; Length = length; ModifiedTicks = modifiedTicks; Exists = exists; }
    public string Path { get; }
    public long Length { get; }
    public long ModifiedTicks { get; }
    public bool Exists { get; }
    public static ThumbnailFingerprint Capture(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new ThumbnailFingerprint(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, true) :
            new ThumbnailFingerprint(file.FullName, 0, 0, false);
    }
    public bool Equals(ThumbnailFingerprint other) => StringComparer.OrdinalIgnoreCase.Equals(Path, other.Path) &&
        Length == other.Length && ModifiedTicks == other.ModifiedTicks && Exists == other.Exists;
    public override bool Equals(object? other) => other is ThumbnailFingerprint value && Equals(value);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Path ?? string.Empty) ^
        Length.GetHashCode() ^ ModifiedTicks.GetHashCode() ^ Exists.GetHashCode();
}

// Main-thread request bookkeeping. Factories may finish synchronously or asynchronously.
public sealed class InFlightRequests<TKey, TValue> where TKey : notnull
{
    private readonly Dictionary<TKey, Task<TValue>> _requests = new Dictionary<TKey, Task<TValue>>();
    private readonly List<TKey> _completed = new List<TKey>();
    public int Count => _requests.Count;
    public void RemoveCompleted()
    {
        foreach (var pair in _requests)
            if (pair.Value.IsCompleted)
            {
                if (pair.Value.IsFaulted) _ = pair.Value.Exception;
                _completed.Add(pair.Key);
            }
        foreach (TKey key in _completed) _requests.Remove(key);
        _completed.Clear();
    }
    public Task<TValue> GetOrStart(TKey key, Func<Task<TValue>> start)
    {
        if (_requests.TryGetValue(key, out Task<TValue> existing) && !existing.IsCompleted) return existing;
        Task<TValue> task = start();
        _requests[key] = task;
        return task;
    }
    public void Clear() => _requests.Clear();
}

// Keep only a small set of oldest keys. Never retain cache entries or textures.
public sealed class ThumbnailEvictionBatch
{
    private readonly (object Key, bool Workshop, long Used)[] _keys = new (object, bool, long)[8];
    private int _count;
    public void Clear()
    {
        Array.Clear(_keys, 0, _count);
        _count = 0;
    }
    public bool Accepts(long used) => _count < _keys.Length || used < _keys[_count - 1].Used;

    public void Consider(object key, bool workshop, long used)
    {
        if (!Accepts(used)) return;
        if (_count < _keys.Length) _count++;
        int index = _count - 1;
        while (index > 0 && _keys[index - 1].Used > used)
        {
            _keys[index] = _keys[index - 1];
            index--;
        }
        _keys[index] = (key, workshop, used);
    }

    public bool TryTake(out (object Key, bool Workshop, long Used) item)
    {
        if (_count == 0) { item = default; return false; }
        item = _keys[0];
        Array.Copy(_keys, 1, _keys, 0, --_count);
        _keys[_count] = default;
        return true;
    }
}

public static class ThumbnailPolicy
{
    public const long BudgetBytes = 268435456;
    public static bool CanEvict(bool displayed, bool requested) => !displayed && !requested;
    public static bool AcceptPage(int expectedGeneration, int generation, int expectedPage, int page,
        bool sameDirectory, bool active) => expectedGeneration == generation && expectedPage == page && sameDirectory && active;
}
