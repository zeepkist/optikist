using System;
using System.Text;

namespace ZeepCentraal.Optikist;

public static class PerformanceSettingsText
{
    public const int MaximumTitleLength = 22;
    public const int MaximumTooltipLineLength = 40;

    // Preserve explicit line breaks and blank lines. Prefer word boundaries;
    // split unbroken tokens only when they cannot fit on one line.
    public static string WrapTooltip(string text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) result.Append('\n');
            string line = lines[i];
            int start = 0;
            while (line.Length - start > MaximumTooltipLineLength)
            {
                int end = start + MaximumTooltipLineLength;
                int split = end;
                while (split > start && !char.IsWhiteSpace(line[split])) split--;
                if (split == start) split = end;
                result.Append(line, start, split - start);
                result.Append('\n');
                start = split;
                while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
            }
            result.Append(line, start, line.Length - start);
        }
        return result.ToString();
    }
}
