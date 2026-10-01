using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ZeepCentraal.Optikist;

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
    public string IndexPath = string.Empty;

    public bool Equals(LevelFileFingerprint? other)
        => other != null &&
           LevelLength == other.LevelLength &&
           LevelWriteTimeUtcTicks == other.LevelWriteTimeUtcTicks &&
           string.Equals(IndexPath, other.IndexPath, StringComparison.OrdinalIgnoreCase) &&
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
    public Dictionary<string, WorkshopMetadataCacheEntry> WorkshopItems =
        new Dictionary<string, WorkshopMetadataCacheEntry>();
}

[Serializable]
public sealed class WorkshopMetadata
{
    public ulong ItemId;
    public string Name = string.Empty;
    public string Author = string.Empty;
    public string PreviewUrl = string.Empty;
    public ulong AuthorSteamId;
    public string AuthorSteamName = string.Empty;
}

[Serializable]
public sealed class WorkshopItemFingerprint : IEquatable<WorkshopItemFingerprint>
{
    public string NormalizedDirectory = string.Empty;
    public bool MetadataExists;
    public long MetadataLength;
    public long MetadataWriteTimeUtcTicks;

    public bool Equals(WorkshopItemFingerprint? other)
        => other != null &&
           string.Equals(NormalizedDirectory, other.NormalizedDirectory, StringComparison.OrdinalIgnoreCase) &&
           MetadataExists == other.MetadataExists &&
           MetadataLength == other.MetadataLength &&
           MetadataWriteTimeUtcTicks == other.MetadataWriteTimeUtcTicks;

    public override bool Equals(object? obj) => Equals(obj as WorkshopItemFingerprint);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(NormalizedDirectory);
}

[Serializable]
public sealed class WorkshopMetadataCacheEntry
{
    public WorkshopItemFingerprint Fingerprint = new WorkshopItemFingerprint();
    public WorkshopMetadata Metadata = new WorkshopMetadata();
}

public sealed class MetadataCache
{
    public const int CurrentSchemaVersion = 3;
    private const string IndexFileName = "indexdata.zeepindex";
    private const string WorkshopMetadataFileName = "metadata.json";

    private readonly object _sync = new object();
    private readonly string _gameAssemblyMvid;
    private readonly Dictionary<string, MetadataCacheEntry> _entries;
    private readonly Dictionary<string, WorkshopMetadataCacheEntry> _workshopItems;
    private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenWorkshopItems = new HashSet<string>(StringComparer.Ordinal);

    private MetadataCache(
        string gameAssemblyMvid,
        Dictionary<string, MetadataCacheEntry> entries,
        Dictionary<string, WorkshopMetadataCacheEntry> workshopItems)
    {
        _gameAssemblyMvid = gameAssemblyMvid;
        _entries = new Dictionary<string, MetadataCacheEntry>(entries, StringComparer.OrdinalIgnoreCase);
        _workshopItems = new Dictionary<string, WorkshopMetadataCacheEntry>(workshopItems, StringComparer.Ordinal);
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
        => new MetadataCache(
            gameAssemblyMvid,
            new Dictionary<string, MetadataCacheEntry>(),
            new Dictionary<string, WorkshopMetadataCacheEntry>());

    public int WorkshopCount
    {
        get
        {
            lock (_sync)
                return _workshopItems.Count;
        }
    }

    public static MetadataCache Load(string path, string gameAssemblyMvid)
    {
        try
        {
            if (!File.Exists(path))
                return Empty(gameAssemblyMvid);

            string json = File.ReadAllText(path);
            MetadataCacheDocument? document = JsonConvert.DeserializeObject<MetadataCacheDocument>(json);
            if (document == null ||
                (document.SchemaVersion < 1 || document.SchemaVersion > CurrentSchemaVersion) ||
                !string.Equals(document.GameAssemblyMvid, gameAssemblyMvid, StringComparison.OrdinalIgnoreCase) ||
                document.Entries == null)
            {
                return Empty(gameAssemblyMvid);
            }

            return new MetadataCache(
                gameAssemblyMvid,
                document.SchemaVersion == CurrentSchemaVersion
                    ? document.Entries : new Dictionary<string, MetadataCacheEntry>(),
                document.SchemaVersion >= 2 && document.WorkshopItems != null
                    ? document.WorkshopItems
                    : new Dictionary<string, WorkshopMetadataCacheEntry>());
        }
        catch (Exception)
        {
            return Empty(gameAssemblyMvid);
        }
    }

    public bool TryGet(FileInfo levelFile, out RawLevelMetadata metadata)
        => TryGet(levelFile, null, out metadata);

    public bool TryGet(FileInfo levelFile, string? indexPath, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        string path;
        LevelFileFingerprint current;
        try
        {
            path = NormalizePath(levelFile.FullName);
            current = CreateFingerprint(levelFile, indexPath);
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
        => Capture(levelFile, null, metadata);

    public bool Capture(FileInfo levelFile, string? indexPath, RawLevelMetadata metadata)
    {
        if (metadata == null || metadata.LoadingFailed || string.IsNullOrWhiteSpace(metadata.UID))
            return false;

        try
        {
            string path = NormalizePath(levelFile.FullName);
            var entry = new MetadataCacheEntry
            {
                Fingerprint = CreateFingerprint(levelFile, indexPath),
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

    public bool TryGetWorkshop(ulong itemId, string directory, out WorkshopMetadata metadata)
    {
        metadata = new WorkshopMetadata();
        string key = itemId.ToString();
        WorkshopItemFingerprint current;
        try
        {
            current = CreateWorkshopFingerprint(directory);
        }
        catch (Exception)
        {
            return false;
        }

        lock (_sync)
        {
            if (!_workshopItems.TryGetValue(key, out WorkshopMetadataCacheEntry? entry) ||
                !entry.Fingerprint.Equals(current) ||
                entry.Metadata.ItemId != itemId ||
                string.IsNullOrWhiteSpace(entry.Metadata.Name))
            {
                _workshopItems.Remove(key);
                return false;
            }

            _seenWorkshopItems.Add(key);
            metadata = entry.Metadata;
            return true;
        }
    }

    public bool CaptureWorkshop(string directory, WorkshopMetadata metadata)
    {
        if (metadata == null || metadata.ItemId == 0 || string.IsNullOrWhiteSpace(metadata.Name))
            return false;

        try
        {
            string key = metadata.ItemId.ToString();
            var entry = new WorkshopMetadataCacheEntry
            {
                Fingerprint = CreateWorkshopFingerprint(directory),
                Metadata = metadata,
            };

            lock (_sync)
            {
                _workshopItems[key] = entry;
                _seenWorkshopItems.Add(key);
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
        lock (_sync)
        {
            var seenEntries = new Dictionary<string, MetadataCacheEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in _seen)
            {
                if (_entries.TryGetValue(key, out MetadataCacheEntry? entry))
                    seenEntries[key] = entry;
            }

            var seenWorkshopItems = new Dictionary<string, WorkshopMetadataCacheEntry>(StringComparer.Ordinal);
            foreach (string key in _seenWorkshopItems)
            {
                if (_workshopItems.TryGetValue(key, out WorkshopMetadataCacheEntry? entry))
                    seenWorkshopItems[key] = entry;
            }

            var document = new MetadataCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                GameAssemblyMvid = _gameAssemblyMvid,
                Entries = seenEntries,
                WorkshopItems = seenWorkshopItems,
            };

            string json = JsonConvert.SerializeObject(document, Formatting.None);
            AtomicTextFile.Write(path, json);
        }
    }

    public static string NormalizePath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            fullPath = @"\\" + fullPath.Substring(8);
        else if (fullPath.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            fullPath = fullPath.Substring(4);
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static LevelFileFingerprint CreateFingerprint(FileInfo levelFile)
        => CreateFingerprint(levelFile, null);

    public static LevelFileFingerprint CreateFingerprint(FileInfo levelFile, string? indexPath)
    {
        levelFile.Refresh();
        if (!levelFile.Exists)
            throw new FileNotFoundException("Level file does not exist.", levelFile.FullName);

        string directory = levelFile.DirectoryName ?? string.Empty;
        var indexFile = new FileInfo(indexPath ?? Path.Combine(directory, IndexFileName));
        indexFile.Refresh();

        return new LevelFileFingerprint
        {
            LevelLength = levelFile.Length,
            LevelWriteTimeUtcTicks = levelFile.LastWriteTimeUtc.Ticks,
            IndexPath = NormalizePath(indexFile.FullName),
            IndexExists = indexFile.Exists,
            IndexLength = indexFile.Exists ? indexFile.Length : 0,
            IndexWriteTimeUtcTicks = indexFile.Exists ? indexFile.LastWriteTimeUtc.Ticks : 0,
        };
    }

    public static WorkshopItemFingerprint CreateWorkshopFingerprint(string directory)
    {
        string normalized = NormalizePath(directory);
        var metadataFile = new FileInfo(Path.Combine(normalized, WorkshopMetadataFileName));
        metadataFile.Refresh();
        return new WorkshopItemFingerprint
        {
            NormalizedDirectory = normalized,
            MetadataExists = metadataFile.Exists,
            MetadataLength = metadataFile.Exists ? metadataFile.Length : 0,
            MetadataWriteTimeUtcTicks = metadataFile.Exists ? metadataFile.LastWriteTimeUtc.Ticks : 0,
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
