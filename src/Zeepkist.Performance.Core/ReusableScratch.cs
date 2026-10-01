using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

// A stack of lists also preserves a caller's scratch data during nested callbacks.
public sealed class ReusableScratch<T>
{
    private readonly List<List<T>> _lists = new List<List<T>>();
    private int _depth;

    public List<T> Rent()
    {
        if (_depth == _lists.Count) _lists.Add(new List<T>());
        List<T> result = _lists[_depth++];
        result.Clear();
        return result;
    }

    public void Return()
    {
        if (_depth != 0) _lists[--_depth].Clear();
    }
}
