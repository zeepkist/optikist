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
    public const int CurrentSchemaVersion = 2;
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

    public static MetadataCache Load(string path, string gameAssemblyMvid, Action<string>? diagnostic = null)
    {
        try
        {
            if (!File.Exists(path))
            {
                diagnostic?.Invoke("Metadata cache missing; starting cold.");
                return Empty(gameAssemblyMvid);
            }

            string json = File.ReadAllText(path);
            MetadataCacheDocument? document = JsonConvert.DeserializeObject<MetadataCacheDocument>(json);
            if (document == null ||
                (document.SchemaVersion != 1 && document.SchemaVersion != CurrentSchemaVersion) ||
                document.Entries == null)
            {
                diagnostic?.Invoke("Metadata cache schema invalid; starting cold.");
                return Empty(gameAssemblyMvid);
            }

            bool sameAssembly = string.Equals(document.GameAssemblyMvid, gameAssemblyMvid, StringComparison.OrdinalIgnoreCase);
            diagnostic?.Invoke(sameAssembly ? "Metadata cache loaded." :
                "Game assembly changed; level entries invalidated, Workshop records retained pending fingerprint validation.");

            return new MetadataCache(
                gameAssemblyMvid,
                sameAssembly ? document.Entries : new Dictionary<string, MetadataCacheEntry>(),
                document.SchemaVersion >= 2 && document.WorkshopItems != null
                    ? document.WorkshopItems
                    : new Dictionary<string, WorkshopMetadataCacheEntry>());
        }
        catch (Exception)
        {
            diagnostic?.Invoke("Metadata cache unreadable; starting cold.");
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

        return TryGet(path, current, out metadata);
    }

    public bool TryGet(string normalizedPath, LevelFileFingerprint current, out RawLevelMetadata metadata)
    {
        string path = normalizedPath;
        metadata = new RawLevelMetadata();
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

    public bool Capture(string normalizedPath, LevelFileFingerprint fingerprint, RawLevelMetadata metadata)
    {
        if (metadata == null || metadata.LoadingFailed || string.IsNullOrWhiteSpace(metadata.UID)) return false;
        lock (_sync)
        {
            _entries[normalizedPath] = new MetadataCacheEntry { Fingerprint = fingerprint, Metadata = metadata };
            _seen.Add(normalizedPath);
        }
        return true;
    }

    public bool TryGetWorkshop(ulong itemId, string directory, out WorkshopMetadata metadata)
    {
        metadata = new WorkshopMetadata();
        WorkshopItemFingerprint current;
        try
        {
            current = CreateWorkshopFingerprint(directory);
        }
        catch (Exception)
        {
            return false;
        }

        return TryGetWorkshop(itemId, current, out metadata);
    }

    public bool TryGetWorkshop(ulong itemId, WorkshopItemFingerprint current, out WorkshopMetadata metadata)
    {
        string key = itemId.ToString();
        metadata = new WorkshopMetadata();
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

    public bool CaptureWorkshop(WorkshopItemFingerprint fingerprint, WorkshopMetadata metadata)
    {
        if (metadata == null || metadata.ItemId == 0 || string.IsNullOrWhiteSpace(metadata.Name)) return false;
        string key = metadata.ItemId.ToString();
        lock (_sync)
        {
            _workshopItems[key] = new WorkshopMetadataCacheEntry { Fingerprint = fingerprint, Metadata = metadata };
            _seenWorkshopItems.Add(key);
        }
        return true;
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
