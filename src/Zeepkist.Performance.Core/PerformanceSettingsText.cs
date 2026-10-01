using System;
using System.Collections.Generic;
using System.Text;

namespace ZeepCentraal.Optikist;

public static class PerformanceSettingsText
{
    public const int MaximumTitleLength = 22;
    public const int MaximumTooltipLineLength = 40;

    // Reflow single line breaks. Blank lines separate intentional paragraphs.
    public static string WrapTooltip(string text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<string>();
        var paragraph = new StringBuilder();
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                AppendParagraph(paragraph, result);
                result.Add(string.Empty);
            }
            else
            {
                if (paragraph.Length > 0) paragraph.Append(' ');
                paragraph.Append(line);
            }
        }
        AppendParagraph(paragraph, result);
        return string.Join("\n", result);
    }

    private static void AppendParagraph(StringBuilder paragraph, List<string> result)
    {
        if (paragraph.Length == 0) return;
        string text = string.Join(" ", paragraph.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        paragraph.Clear();
        int first = result.Count;
        int start = 0;
        while (text.Length - start > MaximumTooltipLineLength)
        {
            int end = start + MaximumTooltipLineLength;
            int split = end;
            while (split > start && text[split] != ' ') split--;
            if (split == start) split = end;
            result.Add(text.Substring(start, split - start));
            start = split;
            while (start < text.Length && text[start] == ' ') start++;
        }
        if (start < text.Length) result.Add(text.Substring(start));

        // Move one word onto a lone final word, without adding lines or leaving
        // a lone word on the preceding line. Long tokens still require splitting.
        int last = result.Count - 1;
        if (last <= first || result[last].IndexOf(' ') >= 0) return;
        string previous = result[last - 1];
        int boundary = previous.LastIndexOf(' ');
        if (boundary <= 0 || previous.IndexOf(' ') == boundary) return;
        string tail = previous.Substring(boundary + 1) + " " + result[last];
        if (tail.Length > MaximumTooltipLineLength) return;
        result[last - 1] = previous.Substring(0, boundary);
        result[last] = tail;
    }
}
