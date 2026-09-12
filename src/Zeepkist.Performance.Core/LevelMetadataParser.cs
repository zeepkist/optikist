using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace ZeepCentraal.Optikist;

public static class LevelMetadataParser
{
    private const string IndexFileName = "indexdata.zeepindex";

    public sealed class Input
    {
        public string Text = string.Empty;
        public bool Index;
        public bool Legacy;
        public bool Failed;
        public RawLevelMetadata? StreamingMetadata;
        public long StreamingTicks;
    }

    public static Input ReadInput(FileInfo file, bool skipIndex)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            int first = PeekFirstNonWhitespace(reader);
            reader.DiscardBufferedData();
            stream.Position = 0;
            if (first != '{' && first != '[')
                return new Input { Legacy = true, Text = reader.ReadLine() + "\n" + reader.ReadLine() + "\n" + reader.ReadLine() };
            string index = Path.Combine(file.DirectoryName ?? string.Empty, IndexFileName);
            if (!skipIndex && File.Exists(index))
            {
                try { return new Input { Index = true, Text = File.ReadAllText(index) }; }
                catch (IOException) { }
            }
            // Avoid retaining several huge level payloads in the bounded worker queue.
            if (stream.Length > 8 * 1024 * 1024)
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                bool valid = TryReadCurrentJson(reader, out RawLevelMetadata streamed);
                return new Input { StreamingMetadata = valid ? streamed : null, Failed = !valid,
                    StreamingTicks = System.Diagnostics.Stopwatch.GetTimestamp() - started };
            }
            return new Input { Text = reader.ReadToEnd() };
        }
        catch (Exception) { return new Input { Failed = true }; }
    }

    public static bool ParseInput(Input input, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata { LoadingFailed = true };
        if (input.Failed) return false;
        if (input.StreamingMetadata != null) { metadata = input.StreamingMetadata; return true; }
        using var reader = new StringReader(input.Text);
        if (input.Legacy) return TryReadLegacy(reader, out metadata);
        if (!input.Index) return TryReadCurrentJson(reader, out metadata);
        try
        {
            LevelIndexDto? index = JsonConvert.DeserializeObject<LevelIndexDto>(input.Text);
            if (index == null || index.IndexVersion != 2 || string.IsNullOrWhiteSpace(index.UID)) return false;
            metadata = index.ToMetadata();
            return true;
        }
        catch (Exception) { return false; }
    }

    public static void WriteReplacementIndex(FileInfo file, RawLevelMetadata metadata)
        => WriteIndex(Path.Combine(file.DirectoryName ?? string.Empty, IndexFileName), metadata);

    public static bool TryRead(FileInfo levelFile, bool writeReplacementIndex, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        try
        {
            using var stream = new FileStream(
                levelFile.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                4096,
                FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            int first = PeekFirstNonWhitespace(reader);
            reader.DiscardBufferedData();
            stream.Position = 0;

            if (first != '{' && first != '[')
                return TryReadLegacy(reader, out metadata);

            string directory = levelFile.DirectoryName ?? string.Empty;
            string indexPath = Path.Combine(directory, IndexFileName);
            if (TryReadCurrentIndex(indexPath, out metadata))
                return true;

            if (!TryReadCurrentJson(reader, out metadata))
                return false;

            if (writeReplacementIndex)
                WriteIndex(indexPath, metadata);
            return true;
        }
        catch (Exception)
        {
            metadata = new RawLevelMetadata { LoadingFailed = true };
            return false;
        }
    }

    public static bool TryReadLegacy(TextReader reader, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        try
        {
            string? identityLine = reader.ReadLine();
            reader.ReadLine();
            string? medalsLine = reader.ReadLine();
            if (!string.IsNullOrEmpty(identityLine))
            {
                if (!LegacyCsvParser.TrySplit(identityLine, out string[] identity))
                    return false;
                if (identity.Length > 1)
                    metadata.Author = identity[1];
                if (identity.Length > 2)
                    metadata.UID = identity[2];
            }

            if (!string.IsNullOrEmpty(medalsLine))
            {
                if (!LegacyCsvParser.TrySplit(medalsLine, out string[] medals))
                    return false;
                for (int index = 0; index < medals.Length && index < 4; index++)
                {
                    if (!float.TryParse(medals[index], NumberStyles.Any, CultureInfo.InvariantCulture, out float value))
                        continue;
                    switch (index)
                    {
                        case 0: metadata.TimeAuthor = value; break;
                        case 1: metadata.TimeGold = value; break;
                        case 2: metadata.TimeSilver = value; break;
                        case 3: metadata.TimeBronze = value; break;
                    }
                }
            }

            metadata.UseLevelV15Data = false;
            return !string.IsNullOrWhiteSpace(metadata.UID);
        }
        catch (Exception)
        {
            metadata = new RawLevelMetadata { LoadingFailed = true };
            return false;
        }
    }

    private static bool TryReadCurrentIndex(string path, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        if (!File.Exists(path))
            return false;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            using var json = new JsonTextReader(reader);
            var serializer = JsonSerializer.CreateDefault();
            LevelIndexDto? index = serializer.Deserialize<LevelIndexDto>(json);
            if (index == null || index.IndexVersion != 2 || string.IsNullOrWhiteSpace(index.UID))
                return false;

            metadata = index.ToMetadata();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryReadCurrentJson(TextReader reader, out RawLevelMetadata metadata)
    {
        metadata = new RawLevelMetadata();
        try
        {
            using var json = new JsonTextReader(reader);
            var serializer = JsonSerializer.CreateDefault();
            LevelEnvelopeDto? level = serializer.Deserialize<LevelEnvelopeDto>(json);
            if (level?.Level == null || string.IsNullOrWhiteSpace(level.Level.UID))
                return false;

            metadata = new RawLevelMetadata
            {
                UID = level.Level.UID ?? string.Empty,
                Author = level.Author?.Name ?? string.Empty,
                Collaborators = level.Author?.Collaborators ?? string.Empty,
                OverrideAuthorName = level.Author?.NameOverride ?? string.Empty,
                TimeAuthor = level.Medals?.Author ?? 0f,
                TimeGold = level.Medals?.Gold ?? 0f,
                TimeSilver = level.Medals?.Silver ?? 0f,
                TimeBronze = level.Medals?.Bronze ?? 0f,
                IsValidated = level.Medals?.IsLegit ?? false,
                UseLevelV15Data = true,
            };
            return true;
        }
        catch (Exception)
        {
            metadata = new RawLevelMetadata { LoadingFailed = true, UseLevelV15Data = true };
            return false;
        }
    }

    private static void WriteIndex(string path, RawLevelMetadata metadata)
    {
        var index = LevelIndexDto.FromMetadata(metadata);
        AtomicTextFile.Write(path, JsonConvert.SerializeObject(index, Formatting.None));
    }

    private static int PeekFirstNonWhitespace(TextReader reader)
    {
        int value;
        do
        {
            value = reader.Read();
        }
        while (value >= 0 && char.IsWhiteSpace((char)value));
        return value;
    }

    private sealed class LevelEnvelopeDto
    {
        public LevelDto? Level { get; set; }
        public AuthorDto? Author { get; set; }
        public MedalsDto? Medals { get; set; }
    }

    private sealed class LevelDto
    {
        public string? UID { get; set; }
    }

    private sealed class AuthorDto
    {
        public string? Name { get; set; }
        public string? Collaborators { get; set; }
        public string? NameOverride { get; set; }
    }

    private sealed class MedalsDto
    {
        public bool IsLegit { get; set; }
        public float Author { get; set; }
        public float Gold { get; set; }
        public float Silver { get; set; }
        public float Bronze { get; set; }
    }

    private sealed class LevelIndexDto
    {
        [JsonProperty("indexVersion")]
        public int IndexVersion = 2;
        [JsonProperty("authorName")]
        public string AuthorName = string.Empty;
        [JsonProperty("collaborators")]
        public string Collaborators = string.Empty;
        [JsonProperty("nameOverride")]
        public string NameOverride = string.Empty;
        [JsonProperty("UID")]
        public string UID = string.Empty;
        [JsonProperty("TimeAuthor")]
        public float TimeAuthor;
        [JsonProperty("TimeGold")]
        public float TimeGold;
        [JsonProperty("TimeSilver")]
        public float TimeSilver;
        [JsonProperty("TimeBronze")]
        public float TimeBronze;

        public RawLevelMetadata ToMetadata()
            => new RawLevelMetadata
            {
                UID = UID,
                Author = AuthorName,
                Collaborators = Collaborators,
                OverrideAuthorName = NameOverride,
                TimeAuthor = TimeAuthor,
                TimeGold = TimeGold,
                TimeSilver = TimeSilver,
                TimeBronze = TimeBronze,
                UseLevelV15Data = true,
            };

        public static LevelIndexDto FromMetadata(RawLevelMetadata metadata)
            => new LevelIndexDto
            {
                AuthorName = metadata.Author,
                Collaborators = metadata.Collaborators,
                NameOverride = metadata.OverrideAuthorName,
                UID = metadata.UID,
                TimeAuthor = metadata.TimeAuthor,
                TimeGold = metadata.TimeGold,
                TimeSilver = metadata.TimeSilver,
                TimeBronze = metadata.TimeBronze,
            };
    }
}
