using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ZeepCentraal.Optikist;

public sealed class SelectedLevelData
{
    public string Json = string.Empty;
    public string[] Lines = Array.Empty<string>();
    public bool IsJson, WroteJson, WroteLines;

    // Match V18's first-character check; leading whitespace does not opt a file into JSON.
    public static bool IsJsonText(string? text) => !string.IsNullOrEmpty(text) && (text![0] == '{' || text[0] == '[');

    public static SelectedLevelData Read(string ioPath, string json, string[] lines, bool isJson, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = new SelectedLevelData { Json = json, Lines = lines, IsJson = isJson };
        if (string.IsNullOrWhiteSpace(ioPath)) return result;
        string text = File.ReadAllText(ioPath);
        token.ThrowIfCancellationRequested();
        result.IsJson = IsJsonText(text);
        if (result.IsJson) { result.Json = text; result.WroteJson = true; }
        else
        {
            var rows = new List<string>();
            using (var reader = new StringReader(text))
            {
                string? row;
                while ((row = reader.ReadLine()) != null) rows.Add(row);
            }
            result.Lines = rows.ToArray();
            result.WroteLines = true;
        }
        return result;
    }
}

public sealed class SelectedLevelHandoff
{
    private int _generation;
    private bool _consumed;
    public int Begin() { _consumed = false; return ++_generation; }
    public void Cancel() { _generation++; _consumed = true; }
    public bool IsCurrent(int generation) => generation == _generation && !_consumed;
    public bool TryConsume(int generation)
    {
        if (!IsCurrent(generation)) return false;
        _consumed = true;
        return true;
    }
}
