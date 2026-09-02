using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class LoadingRuntime
{
    private static readonly object Sync = new object();
    private static MetadataCache? _cache;
    private static string _cachePath = string.Empty;

    public static void Initialize()
    {
        string mvid = typeof(LevelManager).Assembly.ManifestModule.ModuleVersionId.ToString("D");
        _cachePath = Path.Combine(Paths.ConfigPath, "ZeepCentraalPerformance", "level-metadata-cache.json");
        _cache = MetadataCache.Load(_cachePath, mvid);
    }

    public static float GetBudgetSeconds()
        => PerformanceRuntime.Active && PerformanceRuntime.Options.EnableLevelLoadBatching
            ? PerformanceRuntime.Options.LevelLoadBudgetMs / 1000f
            : Time.smoothDeltaTime;

    public static bool TryGetRaw(FileInfo file, out LevelScriptableObject result)
    {
        result = null!;
        if (!PerformanceRuntime.Active ||
            !PerformanceRuntime.Options.EnableMetadataCache ||
            _cache == null ||
            !_cache.TryGet(file, out RawLevelMetadata metadata))
        {
            return false;
        }

        result = CreateScriptableObject(metadata);
        return true;
    }

    public static bool TryGetLevel(FileInfo file, string overrideUid, out LevelScriptableObject result)
    {
        result = null!;
        if (!TryGetRaw(file, out LevelScriptableObject raw))
            return false;

        if (overrideUid != string.Empty)
            raw.UID = overrideUid;

        bool missingAuthorTime = raw.TimeAuthor == 0f;
        if (missingAuthorTime)
        {
            raw.TimeAuthor = 3540f;
            raw.IsValidated = false;
        }
        else
        {
            raw.IsValidated = true;
        }

        if (raw.TimeGold == 0f)
            raw.TimeGold = missingAuthorTime ? 3546f : raw.TimeAuthor + raw.TimeAuthor * 0.1f;
        if (raw.TimeSilver == 0f)
            raw.TimeSilver = missingAuthorTime ? 3552f : raw.TimeAuthor + raw.TimeAuthor * 0.2f;
        if (raw.TimeBronze == 0f)
            raw.TimeBronze = missingAuthorTime ? 3558f : raw.TimeAuthor + raw.TimeAuthor * 0.35f;

        raw.Name = file.Name.Replace(".zeeplevel", string.Empty);
        raw.Path = file.FullName;
        raw.IsTestLevel = false;
        raw.IsAdventureLevel = false;
        raw.UseAvonturenLevel = false;
        result = raw;
        return true;
    }

    public static void Capture(FileInfo file, LevelScriptableObject? level)
    {
        if (!PerformanceRuntime.Active ||
            !PerformanceRuntime.Options.EnableMetadataCache ||
            _cache == null ||
            level == null)
        {
            return;
        }

        _cache.Capture(file, new RawLevelMetadata
        {
            UID = level.UID ?? string.Empty,
            Author = level.Author ?? string.Empty,
            Collaborators = level.Collaborators ?? string.Empty,
            OverrideAuthorName = level.OverrideAuthorName ?? string.Empty,
            TimeAuthor = level.TimeAuthor,
            TimeGold = level.TimeGold,
            TimeSilver = level.TimeSilver,
            TimeBronze = level.TimeBronze,
            IsValidated = level.IsValidated,
            UseLevelV15Data = level.useLevelV15Data,
            LoadingFailed = level.loadingFailed,
        });
    }

    public static async Task FlushAfter(Task task)
    {
        await task.ConfigureAwait(false);
        Flush();
    }

    public static void Flush()
    {
        if (_cache == null || !PerformanceRuntime.Options.EnableMetadataCache)
            return;

        lock (Sync)
        {
            try
            {
                _cache.Save(_cachePath);
            }
            catch (Exception exception)
            {
                PerformanceRuntime.Logger.LogWarning($"Level metadata cache write failed: {exception.Message}");
            }
        }
    }

    public static void Shutdown()
    {
        Flush();
        _cache = null;
    }

    private static LevelScriptableObject CreateScriptableObject(RawLevelMetadata metadata)
    {
        LevelScriptableObject result = ScriptableObject.CreateInstance<LevelScriptableObject>();
        result.UID = metadata.UID;
        result.Author = metadata.Author;
        result.Collaborators = metadata.Collaborators;
        result.OverrideAuthorName = metadata.OverrideAuthorName;
        result.TimeAuthor = metadata.TimeAuthor;
        result.TimeGold = metadata.TimeGold;
        result.TimeSilver = metadata.TimeSilver;
        result.TimeBronze = metadata.TimeBronze;
        result.IsValidated = metadata.IsValidated;
        result.useLevelV15Data = metadata.UseLevelV15Data;
        result.loadingFailed = metadata.LoadingFailed;
        return result;
    }
}

internal static class LoadingPatches
{
    public static bool FastCsvPrefix(string line, ref string[] __result)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableFastLegacyCsvParser)
            return true;

        if (!LegacyCsvParser.TrySplit(line, out string[] values))
            return true;

        __result = values;
        return false;
    }

    public static bool MetadataPrefix(FileInfo file, ref LevelScriptableObject __result)
        => !LoadingRuntime.TryGetRaw(file, out __result);

    public static void MetadataPostfix(FileInfo file, LevelScriptableObject __result)
        => LoadingRuntime.Capture(file, __result);

    public static bool LoadLevelPrefix(FileInfo file, string overrideUID, ref LevelScriptableObject __result)
        => !LoadingRuntime.TryGetLevel(file, overrideUID, out __result);

    public static void LoadAllLevelsPostfix(ref Task __result)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableMetadataCache)
            __result = LoadingRuntime.FlushAfter(__result);
    }

    public static void PrimeGenericPostfix(ref float ___lastInterval)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableLevelLoadBatching)
            ___lastInterval = Time.realtimeSinceStartup;
    }

    public static IEnumerable<CodeInstruction> LevelBudgetTranspiler(IEnumerable<CodeInstruction> source)
    {
        var instructions = new List<CodeInstruction>(source);
        MethodInfo vanilla = AccessTools.PropertyGetter(typeof(Time), nameof(Time.smoothDeltaTime));
        MethodInfo replacement = AccessTools.Method(typeof(LoadingRuntime), nameof(LoadingRuntime.GetBudgetSeconds));
        int replacements = 0;

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(vanilla))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                replacements++;
            }
        }

        if (replacements != 1)
            throw new InvalidOperationException($"Expected one smoothDeltaTime load-budget check, found {replacements}.");

        return instructions;
    }
}
