using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public enum FastLoadStage
{
    Discovery,
    StartupData,
    CatalogAcquisition,
    CatalogRegistration,
    Finalization,
}

public enum FastLoadProgressEventKind
{
    StageStarted,
    ItemCompleted,
    StageCompleted,
    Warning,
    Fallback,
}

public readonly struct FastLoadProgressEvent
{
    public FastLoadProgressEvent(
        FastLoadProgressEventKind kind,
        FastLoadStage stage,
        int current,
        int total,
        string label)
    {
        Kind = kind;
        Stage = stage;
        Current = current;
        Total = total;
        Label = label ?? string.Empty;
    }

    public FastLoadProgressEventKind Kind { get; }
    public FastLoadStage Stage { get; }
    public int Current { get; }
    public int Total { get; }
    public string Label { get; }
}

public sealed class FastLoadProgressTracker
{
    private float _target;
    private float _displayed;

    public float Target => _target;
    public float Displayed => _displayed;

    public float Report(FastLoadStage stage, int current, int total)
    {
        GetRange(stage, out float start, out float end);
        float fraction = total <= 0 ? 1f : Clamp01((float)current / total);
        float next = start + (end - start) * fraction;
        if (next > _target)
            _target = next;
        return _target;
    }

    public float AdvanceFrame()
    {
        if (_displayed >= _target)
            return _displayed;
        _displayed = Math.Min(_target, _displayed + 0.05f);
        return _displayed;
    }

    public void Complete()
    {
        _target = 1f;
    }

    public void Reset()
    {
        _target = 0f;
        _displayed = 0f;
    }

    public static int ScaleSegment(int start, int end, int current, int total)
    {
        if (end < start)
            throw new ArgumentOutOfRangeException(nameof(end));
        if (total <= 0)
            return end;
        float fraction = Clamp01((float)current / total);
        return start + (int)Math.Round((end - start) * fraction);
    }

    public static string FormatCount(string label, int current, int total)
        => total <= 0 ? label : $"{label} — {Math.Max(0, current)}/{Math.Max(0, total)}";

    public static void GetRange(FastLoadStage stage, out float start, out float end)
    {
        switch (stage)
        {
            case FastLoadStage.Discovery: start = 0f; end = 0.05f; break;
            case FastLoadStage.StartupData: start = 0.05f; end = 0.2f; break;
            case FastLoadStage.CatalogAcquisition: start = 0.2f; end = 0.7f; break;
            case FastLoadStage.CatalogRegistration: start = 0.7f; end = 0.95f; break;
            default: start = 0.95f; end = 1f; break;
        }
    }

    private static float Clamp01(float value) => Math.Min(1f, Math.Max(0f, value));
}

public static class FastGameLoadPolicy
{
    public const int SteamBatchSize = 50;
    public const int MaxSteamRequestsInFlight = 2;
    public const int ParserQueueCapacity = 64;

    public static int ParserWorkerCount(int processorCount)
        => Math.Min(2, Math.Max(1, processorCount - 1));

    public static int BatchCount(int itemCount, int batchSize)
    {
        if (itemCount <= 0)
            return 0;
        if (batchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchSize));
        return (itemCount + batchSize - 1) / batchSize;
    }

    public static List<T> RestoreSequence<T>(IEnumerable<SequencedValue<T>> completed)
    {
        var ordered = new List<SequencedValue<T>>(completed);
        ordered.Sort((left, right) => left.Sequence.CompareTo(right.Sequence));
        var result = new List<T>(ordered.Count);
        foreach (SequencedValue<T> item in ordered)
            result.Add(item.Value);
        return result;
    }
}

public readonly struct SequencedValue<T>
{
    public SequencedValue(int sequence, T value)
    {
        Sequence = sequence;
        Value = value;
    }

    public int Sequence { get; }
    public T Value { get; }
}
