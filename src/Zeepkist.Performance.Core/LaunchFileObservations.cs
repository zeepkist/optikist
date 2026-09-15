using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace ZeepCentraal.Optikist;

// One instance per scan generation, accessed only by its sequential reader.
public sealed class LaunchFileObservations
{
    private readonly Dictionary<string, FileInfo> _indexes = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
    public int LevelObservations { get; private set; }
    public int IndexObservations { get; private set; }
    public long AttributeTicks { get; private set; }

    public LevelFileFingerprint Observe(FileInfo level, bool refresh = false)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            // Enumeration-backed FileInfo retains attributes when supported by the runtime.
            // Accessors perform the fallback query when Mono did not populate them.
            if (refresh) level.Refresh();
            LevelObservations++;
            if (!level.Exists) throw new FileNotFoundException("Level disappeared.", level.FullName);
            string directory = level.DirectoryName!;
            if (refresh) _indexes.Remove(directory);
            if (!_indexes.TryGetValue(directory, out FileInfo index))
            {
                index = new FileInfo(Path.Combine(directory, "indexdata.zeepindex"));
                index.Refresh();
                _indexes.Add(directory, index);
                IndexObservations++;
            }
            return new LevelFileFingerprint
            {
                LevelLength = level.Length, LevelWriteTimeUtcTicks = level.LastWriteTimeUtc.Ticks,
                IndexExists = index.Exists, IndexLength = index.Exists ? index.Length : 0,
                IndexWriteTimeUtcTicks = index.Exists ? index.LastWriteTimeUtc.Ticks : 0,
            };
        }
        finally { AttributeTicks += Stopwatch.GetTimestamp() - started; }
    }
}
