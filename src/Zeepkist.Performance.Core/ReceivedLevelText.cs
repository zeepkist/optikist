using System;
using System.Text;

namespace ZeepCentraal.Optikist;

public static class ReceivedLevelText
{
    public static string Join(string[] lines, string newline)
    {
        long capacity = (long)lines.Length * newline.Length;
        for (int index = 0; index < lines.Length; index++) capacity += lines[index]?.Length ?? 0;
        var builder = new StringBuilder((int)Math.Min(capacity, int.MaxValue));
        for (int index = 0; index < lines.Length; index++) builder.Append(lines[index]).Append(newline);
        return builder.ToString();
    }
}
