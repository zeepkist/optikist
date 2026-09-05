using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using ZeepkistNetworking;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class FastProgressionLoader
{
    private static readonly FieldInfo? ProgressionFileField =
        typeof(ProgressionManager).GetField("ProgressionFile", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? ProgressionExtensionField =
        typeof(ProgressionManager).GetField("progFileExtension", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? ProgressionField =
        typeof(ProgressionManager).GetField("Progression", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? GenerateCosmeticsMethod =
        typeof(ProgressionManager).GetMethod(
            "GenerateNewAdventureCosmetic", BindingFlags.Instance | BindingFlags.NonPublic);

    private static bool _ready;
    private static bool _allowVanilla;

    public static IEnumerator WrapPlayerStart(IEnumerator original)
    {
        if (!FastGameLoadRuntime.IsEnabledForLaunch)
            return original;
        return WaitForProgression(original);
    }

    public static bool PrefixLoadProgression()
        => _allowVanilla || !FastGameLoadRuntime.IsEnabledForLaunch;

    public static void PrepareForLaunch()
    {
        _ready = false;
        _allowVanilla = false;
    }

    public static async Task LoadAsync(CancellationToken token)
    {
        ProgressionManager manager = ProgressionManager.Instance;
        string progressionName = (string)ProgressionFileField!.GetValue(manager);
        string extension = (string)ProgressionExtensionField!.GetValue(manager);
        string technicalFolder = ZeepkistFolders.GetTechnicalFolder().FullName;
        string backupFolder = ZeepkistFolders.GetTechnicalBackupFolder().FullName;
        string path = Path.Combine(technicalFolder, progressionName + extension);

        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.StartupData,
            100,
            1000,
            "Loading progression data");

        ProgressionReadResult read = await Task.Run(() => Read(path, token), token);
        token.ThrowIfCancellationRequested();

        ProgressionManager.ProgressionInfo progression =
            read.Progression ?? new ProgressionManager.ProgressionInfo();
        ProgressionField!.SetValue(manager, progression);
        if (read.Corrupt)
        {
            PlayerManager.Instance.messenger.LogError(
                "Progression Corrupted! Creating new progression file. Backups are saved in backups folder!", 10f);
        }

        bool versionChanged = read.Valid && progression.Build != PlayerManager.Instance.version.build;
        if (versionChanged && progression.Version == 15)
            MigrateVersion15Colors(progression);

        await MergeInitialUnlocksAsync(manager, progression, token);

        if (!read.Exists)
        {
            progression.CurrentCosmetics =
                (CosmeticIDs)GenerateCosmeticsMethod!.Invoke(manager, null);
        }
        if (!read.Exists || versionChanged)
        {
            progression.Version = PlayerManager.Instance.version.version;
            progression.Patchv2 = PlayerManager.Instance.version.patch;
            progression.Build = PlayerManager.Instance.version.build;
        }

        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.StartupData,
            180,
            1000,
            "Saving progression data");
        string serialized = await Task.Run(
            () => JsonConvert.SerializeObject(progression, Formatting.Indented), token);
        await Task.Run(
            () => WriteWithVanillaBackups(path, backupFolder, serialized, token), token);
        token.ThrowIfCancellationRequested();

        _ready = true;
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.StartupData,
            200,
            1000,
            read.Exists ? "Progression data ready" : "New progression data created");
    }

    public static void RestoreVanilla()
    {
        if (_ready || ProgressionManager.Instance == null)
            return;
        _allowVanilla = true;
        try
        {
            ProgressionManager.Instance.LoadProgression();
            _ready = true;
        }
        finally
        {
            _allowVanilla = false;
        }
    }

    public static void Shutdown()
    {
        _ready = true;
        _allowVanilla = false;
    }

    private static IEnumerator WaitForProgression(IEnumerator original)
    {
        while (FastGameLoadRuntime.IsEnabledForLaunch && !_ready)
            yield return null;
        while (original.MoveNext())
            yield return original.Current;
    }

    private static ProgressionReadResult Read(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path))
            return new ProgressionReadResult(false, false, false, null);
        try
        {
            string json = File.ReadAllText(path);
            token.ThrowIfCancellationRequested();
            ProgressionManager.ProgressionInfo? progression =
                JsonConvert.DeserializeObject<ProgressionManager.ProgressionInfo>(json);
            if (!IsValid(progression))
                return new ProgressionReadResult(true, false, true, null);
            return new ProgressionReadResult(true, true, false, progression);
        }
        catch (Exception)
        {
            return new ProgressionReadResult(true, false, true, null);
        }
    }

    private static bool IsValid(ProgressionManager.ProgressionInfo? progression)
        => progression != null &&
           progression.CurrentCosmetics != null &&
           progression.AdventureTimes != null &&
           progression.CompletedLevels != null &&
           progression.UnlockedLevels != null &&
           progression.UnlockedZeepkists != null &&
           progression.UnlockedHats != null &&
           progression.UnlockedColors != null &&
           progression.UnlockedGlasses != null &&
           progression.UnlockedWheels != null &&
           progression.UnlockedParagliders != null &&
           progression.UnlockedHorns != null &&
           progression.favorites != null;

    private static async Task MergeInitialUnlocksAsync(
        ProgressionManager manager,
        ProgressionManager.ProgressionInfo progression,
        CancellationToken token)
    {
        var batches = new[]
        {
            new UnlockBatch(manager.InitialZeepkists, progression.UnlockedZeepkists),
            new UnlockBatch(manager.InitialHats, progression.UnlockedHats),
            new UnlockBatch(manager.InitialColors, progression.UnlockedColors),
            new UnlockBatch(manager.InitialGlasses, progression.UnlockedGlasses),
            new UnlockBatch(manager.InitialWheels, progression.UnlockedWheels),
            new UnlockBatch(manager.InitialParagliders, progression.UnlockedParagliders),
            new UnlockBatch(manager.InitialHorns, progression.UnlockedHorns),
        };
        int total = 0;
        foreach (UnlockBatch batch in batches)
            total += batch.Sources.Count;

        int completed = 0;
        var slice = Stopwatch.StartNew();
        foreach (UnlockBatch batch in batches)
        {
            var known = new HashSet<int>(batch.Target);
            foreach (CosmeticItemBase item in batch.Sources)
            {
                token.ThrowIfCancellationRequested();
                int id = item.GetCompleteID();
                if (known.Add(id))
                    batch.Target.Add(id);
                completed++;
                FastGameLoadRuntime.Report(
                    FastLoadProgressEventKind.ItemCompleted,
                    FastLoadStage.StartupData,
                    FastLoadProgressTracker.ScaleSegment(120, 180, completed, total),
                    1000,
                    FastLoadProgressTracker.FormatCount("Applying progression unlocks", completed, total));
                if (slice.Elapsed.TotalMilliseconds < 4)
                    continue;
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
        }
        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
    }

    private static void MigrateVersion15Colors(ProgressionManager.ProgressionInfo progression)
    {
        progression.CurrentCosmetics.color_body = progression.CurrentCosmetics.color;
        progression.CurrentCosmetics.color_leftArm = progression.CurrentCosmetics.color;
        progression.CurrentCosmetics.color_rightArm = progression.CurrentCosmetics.color;
        progression.CurrentCosmetics.color_leftLeg = progression.CurrentCosmetics.color;
        progression.CurrentCosmetics.color_rightLeg = progression.CurrentCosmetics.color;
    }

    private static void WriteWithVanillaBackups(
        string path,
        string backupFolder,
        string contents,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(backupFolder);
        string timestamp = DateTime.Now.ToString("yyyy-M-d_H-m-s");
        string oldBackup = Path.Combine(
            backupFolder, "ProgressionBackup_oldFile_" + timestamp + ".zeepsave");
        string newBackup = Path.Combine(
            backupFolder, "ProgressionBackup_newFile_" + timestamp + ".zeepsave");
        if (File.Exists(path))
            File.Copy(path, oldBackup, true);
        token.ThrowIfCancellationRequested();
        AtomicTextFile.Write(path, contents);
        File.Copy(path, newBackup, true);
    }

    private readonly struct UnlockBatch
    {
        public UnlockBatch(List<CosmeticItemBase> sources, List<int> target)
        {
            Sources = sources;
            Target = target;
        }

        public List<CosmeticItemBase> Sources { get; }
        public List<int> Target { get; }
    }

    private readonly struct ProgressionReadResult
    {
        public ProgressionReadResult(
            bool exists,
            bool valid,
            bool corrupt,
            ProgressionManager.ProgressionInfo? progression)
        {
            Exists = exists;
            Valid = valid;
            Corrupt = corrupt;
            Progression = progression;
        }

        public bool Exists { get; }
        public bool Valid { get; }
        public bool Corrupt { get; }
        public ProgressionManager.ProgressionInfo? Progression { get; }
    }
}
