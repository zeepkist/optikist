using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ZeepCentraal.ZeepkistPerformance;

[Serializable]
public sealed class RawLevelMetadata
{
    public string UID = string.Empty;
    public string Author = string.Empty;
    public string Collaborators = string.Empty;
    public string OverrideAuthorName = string.Empty;
    public float TimeAuthor;
    public float TimeGold;
    public float TimeSilver;
    public float TimeBronze;
    public bool IsValidated;
    public bool UseLevelV15Data;
    public bool LoadingFailed;
}

[Serializable]
public sealed class LevelFileFingerprint : IEquatable<LevelFileFingerprint>
{
    public long LevelLength;
    public long LevelWriteTimeUtcTicks;
    public bool IndexExists;
    public long IndexLength;
    public long IndexWriteTimeUtcTicks;

    public bool Equals(LevelFileFingerprint? other)
        => other != null &&
           LevelLength == other.LevelLength &&
           LevelWriteTimeUtcTicks == other.LevelWriteTimeUtcTicks &&
           IndexExists == other.IndexExists &&
           IndexLength == other.IndexLength &&
           IndexWriteTimeUtcTicks == other.IndexWriteTimeUtcTicks;

    public override bool Equals(object? obj) => Equals(obj as LevelFileFingerprint);
    public override int GetHashCode() => LevelLength.GetHashCode();
}

[Serializable]
public sealed class MetadataCacheEntry
{
    public LevelFileFingerprint Fingerprint = new LevelFileFingerprint();
    public RawLevelMetadata Metadata = new RawLevelMetadata();
}

[Serializable]
public sealed class MetadataCacheDocument
{
    public int SchemaVersion;
    public string GameAssemblyMvid = string.Empty;
    public Dictionary<string, MetadataCacheEntry> Entries = new Dictionary<string, MetadataCacheEntry>();
}

public sealed class MetadataCache
{
    public const int CurrentSchemaVersion = 1;
    private const string IndexFileName = "indexdata.zeepindex";

    private readonly object _sync = new object();
    private readonly string _gameAssemblyMvid;
    private readonly Dictionary<string, MetadataCacheEntry> _entries;
    private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private MetadataCache(string gameAssemblyMvid, Dictionary<string, MetadataCacheEntry> entries)
    {
        _gameAssemblyMvid = gameAssemblyMvid;
        _entries = new Dictionary<string, MetadataCacheEntry>(entries, StringComparer.OrdinalIgnoreCase);
    }

    public int Count
    {
        get
        {
            lock (_sync)
                return _entries.Count;
        }
    }

    public static MetadataCache Empty(string gameAssemblyMvid)
        => new MetadataCache(gameAssemblyMvid, new Dictionary<string, MetadataCacheEntry>());

    public static MetadataCache Load(string path, string gameAssemblyMvid)
    {
        try
        {
            if (!File.Exists(path))
                return Empty(gameAssemblyMvid);

            string json = File.ReadAllText(path);
            MetadataCacheDocument? document = JsonConvert.DeserializeObject<MetadataCacheDocument>(json);
            if (document == null ||
                document.SchemaVersion != CurrentSchemaVersion ||
                !string.Equals(document.GameAssemblyMvid, gameAssemblyMvid, StringComparison.OrdinalIgnoreCase) ||
                document.Entries == null)
            {
                return Empty(gameAssemblyMvid);
            }

            return new MetadataCache(gameAssemblyMvid, document.Entries);
        }
        catch (Exception)
        {
            return Empty(gameAssemblyMvid);
        }
    }

    public bool TryGet(FileInfo levelFile, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        string path;
        LevelFileFingerprint current;
        try
        {
            path = NormalizePath(levelFile.FullName);
            current = CreateFingerprint(levelFile);
        }
        catch (Exception)
        {
            return false;
        }

        lock (_sync)
        {
            if (!_entries.TryGetValue(path, out MetadataCacheEntry? entry) ||
                !entry.Fingerprint.Equals(current) ||
                entry.Metadata.LoadingFailed ||
                string.IsNullOrWhiteSpace(entry.Metadata.UID))
            {
                _entries.Remove(path);
                return false;
            }

            _seen.Add(path);
            metadata = entry.Metadata;
            return true;
        }
    }

    public bool Capture(FileInfo levelFile, RawLevelMetadata metadata)
    {
        if (metadata == null || metadata.LoadingFailed || string.IsNullOrWhiteSpace(metadata.UID))
            return false;

        try
        {
            string path = NormalizePath(levelFile.FullName);
            var entry = new MetadataCacheEntry
            {
                Fingerprint = CreateFingerprint(levelFile),
                Metadata = metadata,
            };

            lock (_sync)
            {
                _entries[path] = entry;
                _seen.Add(path);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Save(string path)
    {
        MetadataCacheDocument document;
        lock (_sync)
        {
            var seenEntries = new Dictionary<string, MetadataCacheEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in _seen)
            {
                if (_entries.TryGetValue(key, out MetadataCacheEntry? entry))
                    seenEntries[key] = entry;
            }

            document = new MetadataCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                GameAssemblyMvid = _gameAssemblyMvid,
                Entries = seenEntries,
            };
        }

        string json = JsonConvert.SerializeObject(document, Formatting.None);
        AtomicTextFile.Write(path, json);
    }

    public static string NormalizePath(string path)
        => Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static LevelFileFingerprint CreateFingerprint(FileInfo levelFile)
    {
        levelFile.Refresh();
        if (!levelFile.Exists)
            throw new FileNotFoundException("Level file does not exist.", levelFile.FullName);

        string directory = levelFile.DirectoryName ?? string.Empty;
        var indexFile = new FileInfo(Path.Combine(directory, IndexFileName));
        indexFile.Refresh();

        return new LevelFileFingerprint
        {
            LevelLength = levelFile.Length,
            LevelWriteTimeUtcTicks = levelFile.LastWriteTimeUtc.Ticks,
            IndexExists = indexFile.Exists,
            IndexLength = indexFile.Exists ? indexFile.Length : 0,
            IndexWriteTimeUtcTicks = indexFile.Exists ? indexFile.LastWriteTimeUtc.Ticks : 0,
        };
    }
}

public static class AtomicTextFile
{
    public static void Write(string path, string contents)
    {
        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
            throw new ArgumentException("Path must include a directory.", nameof(path));

        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, Path.GetFileName(path) + ".tmp-" + Guid.NewGuid().ToString("N"));
        string backupPath = path + ".bak";

        try
        {
            File.WriteAllText(temporaryPath, contents);
            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, backupPath, true);
                if (File.Exists(backupPath))
                    File.Delete(backupPath);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
