using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

// Presentation is independent of weighted progress. Hidden rows retain their weight.
public sealed class FastLoadRows
{
    private readonly string?[] _rows = new string?[10];
    private string _notice = string.Empty;
    private int _noticeFrame = -1;

    public void Report(FastLoadProgressEvent value)
    {
        if (value.Kind == FastLoadProgressEventKind.Warning || value.Kind == FastLoadProgressEventKind.Fallback)
        {
            _notice = value.Kind == FastLoadProgressEventKind.Fallback ? "Standard loading" : "Load warning";
            _noticeFrame = -1;
            if (value.Kind == FastLoadProgressEventKind.Fallback) Array.Clear(_rows, 0, _rows.Length);
            return;
        }
        int index = (int)value.Stage;
        if (index < 0 || index >= _rows.Length) throw new ArgumentOutOfRangeException(nameof(value));
        _rows[index] = value.Kind == FastLoadProgressEventKind.StageCompleted ||
            value.Total <= 0 || value.Current >= value.Total
            ? null : FastLoadLabel.Fit(value.Label);
    }

    public void Present(int frame, List<string> output)
    {
        output.Clear();
        if (_notice.Length != 0)
        {
            if (_noticeFrame < 0) _noticeFrame = frame;
            if (_noticeFrame == frame) output.Add(_notice);
            else _notice = string.Empty;
        }
        foreach (string? label in _rows)
            if (!string.IsNullOrEmpty(label)) output.Add(label!);
    }

    public void Reset()
    {
        Array.Clear(_rows, 0, _rows.Length);
        _notice = string.Empty;
        _noticeFrame = -1;
    }
}
