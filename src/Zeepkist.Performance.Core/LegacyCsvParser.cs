using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public static class LegacyCsvParser
{
    public static bool TrySplit(string line, out string[] values)
    {
        values = Array.Empty<string>();
        if (line == null || line.IndexOf(',') < 0)
            return false;

        var result = new List<string>(40);
        int cursor = 0;

        while (cursor <= line.Length)
        {
            if (cursor == line.Length)
            {
                result.Add(string.Empty);
                values = result.ToArray();
                return true;
            }

            if (line[cursor] != '"')
            {
                int comma = line.IndexOf(',', cursor);
                if (comma < 0)
                {
                    result.Add(line.Substring(cursor));
                    values = result.ToArray();
                    return true;
                }

                result.Add(line.Substring(cursor, comma - cursor));
                cursor = comma + 1;
                continue;
            }

            int contentStart = ++cursor;
            int closingQuote = -1;
            while (cursor < line.Length)
            {
                if (line[cursor] != '"')
                {
                    cursor++;
                    continue;
                }

                if (cursor + 1 < line.Length && line[cursor + 1] == '"')
                {
                    cursor += 2;
                    continue;
                }

                closingQuote = cursor;
                break;
            }

            if (closingQuote < 0 || closingQuote + 1 >= line.Length || line[closingQuote + 1] != ',')
                return false;

            result.Add(line.Substring(contentStart, closingQuote - contentStart));
            cursor = closingQuote + 2;
        }

        return false;
    }
}
