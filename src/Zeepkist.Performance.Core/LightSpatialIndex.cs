using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist;

public readonly struct LightSpatialEntry
{
    public LightSpatialEntry(int id, NumericBounds bounds) { Id = id; Bounds = bounds; }
    public int Id { get; }
    public NumericBounds Bounds { get; }
}

// Balanced bounds tree. Invalid bounds stay conservative; query never discards uncertain geometry.
public sealed class LightSpatialIndex
{
    private struct Node { public NumericBounds Bounds; public int Parent, Left, Right, Id; public bool Leaf; }
    private sealed class EntryComparer : IComparer<LightSpatialEntry>
    {
        public int Compare(LightSpatialEntry left, LightSpatialEntry right)
        { int result = left.Bounds.Center.X.CompareTo(right.Bounds.Center.X); return result != 0 ? result : left.Id.CompareTo(right.Id); }
    }
    private static readonly EntryComparer Comparer = new EntryComparer();
    private readonly List<LightSpatialEntry> _entries = new List<LightSpatialEntry>();
    private readonly List<Node> _nodes = new List<Node>();
    private readonly Dictionary<int, int> _leaves = new Dictionary<int, int>();
    public int Count => _leaves.Count;
    public void Rebuild(IReadOnlyList<LightSpatialEntry> entries)
    {
        _entries.Clear(); _nodes.Clear(); _leaves.Clear();
        for (int index = 0; index < entries.Count; index++) _entries.Add(entries[index]);
        _entries.Sort(Comparer);
        if (_entries.Count != 0) Build(0, _entries.Count, -1);
    }
    private int Build(int start, int count, int parent)
    {
        int index = _nodes.Count; _nodes.Add(default);
        if (count == 1)
        {
            var entry = _entries[start];
            _leaves.Add(entry.Id, index);
            _nodes[index] = new Node { Id = entry.Id, Bounds = entry.Bounds, Leaf = true, Parent = parent };
        }
        else
        {
            int half = count / 2, left = Build(start, half, index), right = Build(start + half, count - half, index);
            _nodes[index] = new Node { Left = left, Right = right, Parent = parent, Bounds = Union(_nodes[left].Bounds, _nodes[right].Bounds) };
        }
        return index;
    }
    public bool Update(int id, NumericBounds bounds)
    {
        if (!_leaves.TryGetValue(id, out int index)) return false;
        Node leaf = _nodes[index]; if (leaf.Bounds.Matches(bounds)) return true;
        leaf.Bounds = bounds; _nodes[index] = leaf;
        for (int parent = leaf.Parent; parent >= 0; parent = _nodes[parent].Parent)
        {
            Node node = _nodes[parent]; node.Bounds = Union(_nodes[node.Left].Bounds, _nodes[node.Right].Bounds); _nodes[parent] = node;
        }
        return true;
    }
    public void Query(NumericViewer viewer, ISet<int> results)
    { if (_nodes.Count != 0) QueryNode(0, viewer, results); }
    private void QueryNode(int index, NumericViewer viewer, ISet<int> results)
    {
        Node node = _nodes[index];
        if (!NumericalPolicy.Intersects(node.Bounds, viewer, out _)) return;
        if (node.Leaf) results.Add(node.Id);
        else { QueryNode(node.Left, viewer, results); QueryNode(node.Right, viewer, results); }
    }
    private static NumericBounds Union(NumericBounds left, NumericBounds right)
    {
        if (!NumericalPolicy.ValidBounds(left) || !NumericalPolicy.ValidBounds(right))
            return new NumericBounds { Center = new NumericVector(float.NaN, 0, 0) };
        var minimum = new NumericVector(Math.Min(left.Center.X - left.Extents.X, right.Center.X - right.Extents.X),
            Math.Min(left.Center.Y - left.Extents.Y, right.Center.Y - right.Extents.Y), Math.Min(left.Center.Z - left.Extents.Z, right.Center.Z - right.Extents.Z));
        var maximum = new NumericVector(Math.Max(left.Center.X + left.Extents.X, right.Center.X + right.Extents.X),
            Math.Max(left.Center.Y + left.Extents.Y, right.Center.Y + right.Extents.Y), Math.Max(left.Center.Z + left.Extents.Z, right.Center.Z + right.Extents.Z));
        return new NumericBounds { Center = new NumericVector((minimum.X + maximum.X) * 0.5f, (minimum.Y + maximum.Y) * 0.5f, (minimum.Z + maximum.Z) * 0.5f),
            Extents = new NumericVector((maximum.X - minimum.X) * 0.5f, (maximum.Y - minimum.Y) * 0.5f, (maximum.Z - minimum.Z) * 0.5f) };
    }
}
