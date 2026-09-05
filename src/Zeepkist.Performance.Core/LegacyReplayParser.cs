using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ZeepCentraal.ZeepkistPerformance;

public sealed class LegacyReplayData
{
    public string Path = string.Empty;
    public string UID = string.Empty;
    public string RUID = string.Empty;
    public string LevelName = string.Empty;
    public string Author = string.Empty;
    public float Time;
    public bool UseTime;
    public int AmountOfPlayers;
    public List<float> Splits = new List<float>();
}

public static class LegacyReplayParser
{
    public static bool TryRead(FileInfo file, out LegacyReplayData replay)
    {
        replay = new LegacyReplayData { Path = file.FullName };
        try
        {
            using var stream = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                4096,
                FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            string? identityLine = reader.ReadLine();
            string? timingLine = reader.ReadLine();
            if (identityLine == null || timingLine == null ||
                !LegacyCsvParser.TrySplit(identityLine, out string[] identity) ||
                !LegacyCsvParser.TrySplit(timingLine, out string[] timings) ||
                identity.Length == 0 || string.IsNullOrWhiteSpace(identity[0]))
            {
                return false;
            }

            replay.UID = identity[0];
            if (identity.Length > 1)
                replay.LevelName = identity[1];
            if (identity.Length > 2)
                replay.Author = identity[2];
            for (int index = 0; index < timings.Length; index++)
            {
                if (!float.TryParse(timings[index], NumberStyles.Any, CultureInfo.InvariantCulture, out float value))
                    continue;
                if (index == 0)
                    replay.Time = value;
                else
                    replay.Splits.Add(value);
            }

            string? flagsLine = reader.ReadLine();
            if (!string.IsNullOrEmpty(flagsLine) && LegacyCsvParser.TrySplit(flagsLine, out string[] flags))
            {
                replay.UseTime = flags.Length > 0 && flags[0] == "ja";
                if (flags.Length > 1 && int.TryParse(flags[1], out int players))
                    replay.AmountOfPlayers = players;
            }

            string? replayUidLine = reader.ReadLine();
            if (!string.IsNullOrEmpty(replayUidLine) &&
                LegacyCsvParser.TrySplit(replayUidLine, out string[] replayUid) && replayUid.Length > 0)
            {
                replay.RUID = replayUid[0];
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

public sealed class LaunchOptionLatch
{
    public bool IsLatched { get; private set; }
    public bool Value { get; private set; }

    public bool Latch(bool value)
    {
        if (!IsLatched)
        {
            Value = value;
            IsLatched = true;
        }
        return Value;
    }

    public void Reset()
    {
        IsLatched = false;
        Value = false;
    }
}
