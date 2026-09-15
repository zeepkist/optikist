using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ZeepCentraal.Optikist;

internal static class FastGameLoadRuntime
{
    private static readonly MethodInfo? BeginLoadingMethod =
        typeof(GameLoader).GetMethod("BeginLoading", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? LevelLoadingProgressMethod =
        typeof(GameLoader).GetMethod("OnLevelLoadingProgress", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? StatusField =
        typeof(GameLoader).GetField("Status", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? SliderField =
        typeof(GameLoader).GetField("ProgressSlider", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? LoadingPanelField =
        typeof(GameLoader).GetField("LoadingPanel", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? ListenField =
        typeof(GameLoader).GetField("listenToLoading", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? ReplayDirectoryField =
        typeof(ReplayManager).GetField("ReplayDirectory", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? ReplaysField =
        typeof(ReplayManager).GetField("Replays", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static readonly FastLoadWorkers Parsers = new FastLoadWorkers(Environment.ProcessorCount);
    private static readonly FastLoadFrameBudget FrameBudget = new FastLoadFrameBudget();
    internal static bool SliceExpired
        => FrameBudget.IsExpired(Time.frameCount, Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency);

    private static readonly FastLoadProgressTracker Progress = new FastLoadProgressTracker();
    private static readonly FastLoadRows Rows = new FastLoadRows();
    private static readonly List<string> VisibleRows = new List<string>(11);
    private static readonly LaunchOptionLatch FastLoadLatch = new LaunchOptionLatch();
    private static readonly LaunchOptionLatch SkipIntroLatch = new LaunchOptionLatch();
    private static readonly Dictionary<FastLoadStage, Stopwatch> StageTimers =
        new Dictionary<FastLoadStage, Stopwatch>();
    private static readonly List<FrameWaiter> FrameWaiters = new List<FrameWaiter>();
    private static CancellationTokenSource? _launchCancellation;
    private static GameLoader? _activeLoader;
    private static LoadIntroScene2? _bootstrap;
    private static readonly FastLoadHandoff Handoff = new FastLoadHandoff();
    private static UnityAction<float, string>? _progressCallback;
    private static string _label = "Preparing game load";
    private static int _lastUiFrame = -1;
    private static bool _running;
    private static bool _forceVanillaGameLoader;
    private static double _maximumMainThreadSliceMs;
    private static readonly Dictionary<string, LaunchWorkTotals> MeasuredWork = new Dictionary<string, LaunchWorkTotals>();
    private static int _launchSceneHandle = -1;

    public static bool ModuleAvailable { get; private set; }
    public static bool CatalogOwnershipActive => _running;
    public static bool VanillaFallbackActive => _forceVanillaGameLoader;
    public static bool IsEnabledForLaunch => ModuleAvailable && PerformanceRuntime.Active &&
        (FastLoadLatch.IsLatched ? FastLoadLatch.Value : PerformanceRuntime.Options.EnableFastGameLoad);
    public static CancellationToken LaunchToken => _launchCancellation?.Token ?? CancellationToken.None;
    public static event Action<FastLoadProgressEvent>? ProgressEvent;

    public static void ConfigureModule(bool available)
    {
        ModuleAvailable = available;
        if (!available)
            LoadingRuntime.CancelPendingCacheLoad();
    }

    public static bool SkipIntroForLaunch => IsEnabledForLaunch && SkipIntroLatch.Value;

    public static bool LatchForLaunch()
    {
        if (!ModuleAvailable || !PerformanceRuntime.Active) return false;
        SkipIntroLatch.Latch(PerformanceRuntime.Options.SkipIntro);
        return FastLoadLatch.Latch(PerformanceRuntime.Options.EnableFastGameLoad);
    }

    public static void BeginInBootstrap(LoadIntroScene2 loader)
    {
        _bootstrap = loader;
        BeginLoadingPrefix(null);
    }

    public static bool BeginLoadingPrefix(GameLoader? __instance)
    {
        if (__instance != null && Handoff.TryConsume(__instance.gameObject.scene.name))
        {
            _ = ResumePresentationAsync(__instance);
            return false;
        }
        if (_forceVanillaGameLoader || !ModuleAvailable || !PerformanceRuntime.Active)
            return true;

        bool enabled = LatchForLaunch();
        if (!enabled || _running)
            return !enabled;

        Progress.Reset();
        Rows.Reset();
        StageTimers.Clear();
        _label = "Preparing game load";
        _lastUiFrame = -1;
        _maximumMainThreadSliceMs = 0;
        MeasuredWork.Clear();
        _running = true;
        FastProgressionLoader.PrepareForLaunch();
        _launchCancellation?.Cancel();
        _launchCancellation?.Dispose();
        _launchCancellation = new CancellationTokenSource();
        _activeLoader = __instance;
        _launchSceneHandle = (__instance != null ? __instance.gameObject : _bootstrap!.gameObject).scene.handle;
        _ = RunGameLoaderAsync(__instance, _launchCancellation.Token);
        return false;
    }

    public static void Tick()
    {
        ConsolidatedLoadingView.Tick();
        _ = SliceExpired;
        PumpFrameWaiters();
        if (!_running || Time.renderedFrameCount == _lastUiFrame)
            return;
        _lastUiFrame = Time.renderedFrameCount;
        float displayed = Progress.AdvanceFrame();
        Rows.Present(Time.renderedFrameCount, VisibleRows);
        string labels = string.Join("\n", VisibleRows);
        // The fallback scene retains its original single-label layout.
        _progressCallback?.Invoke(displayed, VisibleRows.Count == 0 ? string.Empty : VisibleRows[0]);
        if (_progressCallback == null)
            SetUi(_activeLoader, displayed, labels);
    }

    public static void Report(
        FastLoadProgressEventKind kind,
        FastLoadStage stage,
        int current,
        int total,
        string label)
    {
        if (!_running) return;
        _ = SliceExpired;
        int start = 0, end = total;
        switch (stage)
        {
            case FastLoadStage.StartupData: end = 100; break;
            case FastLoadStage.Progression: start = 100; end = 200; break;
            case FastLoadStage.Replays: start = 200; end = 450; break;
            case FastLoadStage.Cosmetics: start = 450; end = 850; break;
        }
        if (kind != FastLoadProgressEventKind.Warning && kind != FastLoadProgressEventKind.Fallback)
            Progress.Report(stage, current - start, end - start);
        _label = label;
        var progressEvent = new FastLoadProgressEvent(kind, stage, current, total, label);
        Rows.Report(FastLoadText.ForRows(kind, stage, current - start, end - start, label));
        ProgressEvent?.Invoke(progressEvent);
        if (kind == FastLoadProgressEventKind.StageStarted && !StageTimers.ContainsKey(stage))
            StageTimers[stage] = Stopwatch.StartNew();
        if (kind == FastLoadProgressEventKind.StageCompleted && StageTimers.TryGetValue(stage, out Stopwatch timer))
        {
            timer.Stop();
            PerformanceRuntime.Logger.LogInfo($"Fast game load stage {stage}: {timer.Elapsed.TotalMilliseconds:F0} ms.");
            StageTimers.Remove(stage);
        }
        if (kind == FastLoadProgressEventKind.Fallback || kind == FastLoadProgressEventKind.Warning)
            PerformanceRuntime.Logger.LogWarning(label);
    }

    public static Task NextFrame()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        FrameWaiters.Add(new FrameWaiter(Time.frameCount, completion));
        return completion.Task;
    }

    public static void ObserveMainThreadSlice(double milliseconds)
    {
        if (!_running || _launchSceneHandle == -1) return;
        _ = SliceExpired;
        milliseconds = FrameBudget.Elapsed;
        if (milliseconds > _maximumMainThreadSliceMs)
        {
            _maximumMainThreadSliceMs = milliseconds;
            if (milliseconds > 8)
                PerformanceRuntime.Logger.LogInfo($"Fast load peak elapsed frame-budget span: {milliseconds:F2} ms (not exclusive mod CPU); active work: {_label}.");
        }
    }

    internal static void ObserveSynchronousWork(string name, long started)
    {
        if (!_running || _launchSceneHandle == -1) return;
        if (!MeasuredWork.TryGetValue(name, out LaunchWorkTotals totals))
            MeasuredWork.Add(name, totals = new LaunchWorkTotals());
        totals.Observe(true, (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency);
    }

    public static void OnOptionsChanged()
    {
        if (!FastLoadLatch.IsLatched && !PerformanceRuntime.Options.EnableFastGameLoad)
        {
            _launchCancellation?.Cancel();
            LoadingRuntime.CancelPendingCacheLoad();
        }
    }

    public static void SceneUnloaded(Scene scene)
    {
        if ((_activeLoader != null && _activeLoader.gameObject.scene == scene) ||
            _launchSceneHandle == scene.handle)
            CancelLaunch();
        BootSceneLoadRuntime.SceneUnloaded(scene);
    }

    public static void Shutdown()
    {
        CancelLaunch();
        BootSceneLoadRuntime.Shutdown();
        FastLoadLatch.Reset();
        SkipIntroLatch.Reset();
        FastProgressionLoader.Shutdown();
        _forceVanillaGameLoader = false;
        Handoff.Reset();
        ModuleAvailable = false;
    }

    public static bool PrepareStartupFolders(OnStartupCopyZeepkistFolder instance)
    {
        if (!IsEnabledForLaunch)
            return true;
        try
        {
            var target = new DirectoryInfo(PlayerManager.GetTargetFolder());
            bool firstRun = !Directory.Exists(Path.Combine(target.FullName, "Zeepkist"));
            string root = Path.Combine(target.FullName, "Zeepkist");
            string levels = Directory.CreateDirectory(Path.Combine(root, "Levels")).FullName;
            Directory.CreateDirectory(Path.Combine(root, "Backups"));
            Directory.CreateDirectory(Path.Combine(root, "Autosaves"));
            Directory.CreateDirectory(Path.Combine(root, "Replays"));
            Directory.CreateDirectory(Path.Combine(root, "Playlists"));
            if (firstRun)
            {
                TextAsset example = Resources.Load<TextAsset>("ExampleLevel/Example");
                Texture2D thumbnail = Resources.Load<Texture2D>("ExampleLevel/Example_Thumbnail");
                File.WriteAllBytes(Path.Combine(levels, "Example_Thumbnail.jpg"), thumbnail.EncodeToJPG());
                File.WriteAllText(Path.Combine(levels, "Example.zeeplevel"), example.text, Encoding.UTF8);
            }
            return false;
        }
        catch (Exception exception)
        {
            instance.manager.catchError = exception.ToString();
            instance.manager.catchPath = Path.Combine(PlayerManager.GetTargetFolder(), "Zeepkist");
            instance.startGameScript.sceneName = instance.errorLevel;
            throw;
        }
    }

    public static void PreSizePlayerStrings(PlayerManager manager)
    {
        if (!IsEnabledForLaunch)
            return;
        if (manager.percentageStringDictionary.Count == 0)
            manager.percentageStringDictionary = new Dictionary<int, string>(799);
        if (manager.angleStringDictionary.Count == 0)
            manager.angleStringDictionary = new Dictionary<int, string>(721);
        if (manager.velocityStringDictionary.Count == 0)
            manager.velocityStringDictionary = new Dictionary<int, string>(17999);
    }

    private static async Task RunGameLoaderAsync(GameLoader? loader, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        Task? catalogTask = null;
        Task? progressionTask = null;
        Task? replayTask = null;
        Task? pruningTask = null;
        try
        {
            if (loader != null)
            {
                ((GameObject)LoadingPanelField!.GetValue(loader)).SetActive(true);
                ListenField!.SetValue(loader, true);
                _progressCallback = (UnityAction<float, string>)Delegate.CreateDelegate(
                    typeof(UnityAction<float, string>), loader, LevelLoadingProgressMethod!);
            }
            FastCatalogLoader.StartAdventurePreparation(LevelManager.Instance, token);
            await MigrateLooseFilesAsync(token);
            pruningTask = PruneBackupsAsync(token);
            catalogTask = LevelManager.Instance.LoadAllLevels(OnCatalogProgress);
            progressionTask = FastProgressionLoader.LoadAsync(token);
            replayTask = LoadAndMigrateReplaysAsync(token);
            await progressionTask;
            await FastCosmeticLoader.InitializeAsync(token);
            await replayTask;
            await pruningTask;

            while (!catalogTask.IsCompleted)
                await NextFrame();
            await catalogTask;
            token.ThrowIfCancellationRequested();

            await ConfigureLauncherRacersAsync(loader, token);
            Progress.Complete();
            _label = string.Empty;

            if (loader != null) ListenField!.SetValue(loader, false);
            SetUi(loader, 1f, _label);
            // All writes/commits are complete. The expected destination unload must not cancel handoff.
            _launchSceneHandle = -1;
            LaunchDiagnostics.Mark("Staged work complete; destination handoff");
            foreach (var work in MeasuredWork)
                PerformanceRuntime.Logger.LogInfo($"Measured synchronous work {work.Key}: calls={work.Value.Count}; total={work.Value.TotalMilliseconds:F2} ms; max={work.Value.MaximumMilliseconds:F2} ms. Wall-clock call time, excludes coroutine waits.");
            if (SkipIntroPolicy.BypassPresentation(SkipIntroForLaunch, true))
                EnterMenuWithoutIntro(loader == null);
            else if (loader == null)
            {
                Handoff.CompleteBootstrap(false);
                ConsolidatedLoadingView.LoadDestination("IntroScene3");
            }
            else
                loader.AnimateTheWhite(true, 0.2f, 0f);
            PerformanceRuntime.Logger.LogInfo(
                $"Fast game load finished in {timer.Elapsed.TotalSeconds:F2} s; " +
                $"maximum elapsed frame-budget span {_maximumMainThreadSliceMs:F2} ms (not exclusive mod CPU).");
        }
        catch (OperationCanceledException)
        {
            ObserveBackgroundFailure(pruningTask);
            ObserveBackgroundFailure(catalogTask);
            ObserveBackgroundFailure(progressionTask);
            ObserveBackgroundFailure(replayTask);
            if (token == LaunchToken) FastCatalogLoader.ObserveAdventureFailure();
            if (loader != null)
                SetUi(loader, Progress.Displayed, "Game loading cancelled");
        }
        catch (Exception exception)
        {
            if (token != LaunchToken || token.IsCancellationRequested)
            {
                ObserveBackgroundFailure(pruningTask);
                ObserveBackgroundFailure(catalogTask);
                ObserveBackgroundFailure(progressionTask);
                ObserveBackgroundFailure(replayTask);
                return;
            }
            _launchCancellation?.Cancel();
            ObserveBackgroundFailure(catalogTask);
            ObserveBackgroundFailure(progressionTask);
            ObserveBackgroundFailure(replayTask);
            FastCatalogLoader.ObserveAdventureFailure();
            PerformanceRuntime.Logger.LogWarning(
                $"Fast game load coordinator failed; restoring vanilla launch: {exception.GetBaseException().Message}");
            if (loader == null && _bootstrap == null)
                return;
            SetUi(loader, Progress.Displayed, "Using standard loader");
            // Cancellation alone does not stop continuations already queued on Unity's context.
            // Drain owned tasks before restoring vanilla's mutable dictionaries.
            foreach (Task? task in new[] { catalogTask, progressionTask, replayTask, pruningTask })
            {
                if (task == null) continue;
                try { await task; } catch { }
            }
            FastCosmeticLoader.RestoreForVanilla();
            FastProgressionLoader.RestoreVanilla();
            _forceVanillaGameLoader = true;
            Handoff.Reset();
            Rows.Reset();
            ConsolidatedLoadingView.Release();
            if (loader != null) BeginLoadingMethod!.Invoke(loader, null);
            else SceneManager.LoadSceneAsync("IntroScene3");
        }
        finally
        {
            if (loader != null)
                ListenField!.SetValue(loader, false);
            if (token == LaunchToken)
            {
                _running = false;
                _progressCallback = null;
                _activeLoader = null;
                _bootstrap = null;
            }
        }
    }

    private static async Task PruneBackupsAsync(CancellationToken token)
    {
        Report(FastLoadProgressEventKind.StageStarted, FastLoadStage.Backups, 0, 1, "Backups");
        await BackupPruner.RunBackupPrune(bytes =>
        {
            if (!token.IsCancellationRequested && token == LaunchToken)
                Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.Backups, 0, 1, "Backups");
        });
        token.ThrowIfCancellationRequested();
        Report(FastLoadProgressEventKind.StageCompleted, FastLoadStage.Backups, 1, 1, string.Empty);
    }

    private static void ObserveBackgroundFailure(Task? task)
    {
        if (task == null || task.Status == TaskStatus.RanToCompletion)
            return;
        _ = task.ContinueWith(
            failed => _ = failed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void OnCatalogProgress(float progress, string status)
    {
        int current = (int)(Math.Max(0f, Math.Min(1f, progress)) * 1000f);
        Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.CatalogAcquisition,
            current, 1000, "Vanilla fallback — " + status);
    }

    private static async Task MigrateLooseFilesAsync(CancellationToken token)
    {
        Report(FastLoadProgressEventKind.StageStarted, FastLoadStage.StartupData, 0, 1000,
            "Preparing folders and migrating loose files");
        string levelsPath = ZeepkistFolders.GetLevelsFolder().FullName;
        string backupsPath = ZeepkistFolders.GetLevelsBackupFolder().FullName;
        string legacyBackupPath = ZeepkistFolders.GetLevelsBackupFolderDatetimePreV16().FullName;
        Directory.CreateDirectory(legacyBackupPath);
        List<MigrationOperation> operations = await Task.Run(() =>
            DiscoverMigrationOperations(levelsPath, backupsPath, legacyBackupPath, token), token);

        var slice = Stopwatch.StartNew();
        for (int index = 0; index < operations.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            MigrationOperation operation = operations[index];
            switch (operation.Kind)
            {
                case MigrationKind.LooseLevel:
                    MoveLooseLevel(new FileInfo(operation.Source));
                    break;
                case MigrationKind.BackupDirectory:
                    TryMoveDirectory(operation.Source, operation.Destination);
                    break;
                case MigrationKind.EmptyBackupDirectory:
                    TryDeleteEmptyDirectory(operation.Source);
                    break;
                default:
                    TryMove(operation.Source, operation.Destination);
                    break;
            }
            Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.StartupData,
                FastLoadProgressTracker.ScaleSegment(0, 100, index + 1, operations.Count), 1000,
                FastLoadProgressTracker.FormatCount("Migration", index + 1, operations.Count));
            if (FastGameLoadRuntime.SliceExpired)
            {
                ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await NextFrame();
                slice.Restart();
            }
        }
        ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.StartupData, 100, 1000,
            operations.Count == 0 ? "Folders ready — no loose files to migrate" : "Folder migration complete");
    }

    private static List<MigrationOperation> DiscoverMigrationOperations(
        string levelsPath,
        string backupsPath,
        string legacyBackupPath,
        CancellationToken token)
    {
        var operations = new List<MigrationOperation>();
        var levels = new DirectoryInfo(levelsPath);
        foreach (FileInfo file in levels.GetFiles("*.zeeplevel", SearchOption.TopDirectoryOnly))
        {
            token.ThrowIfCancellationRequested();
            operations.Add(new MigrationOperation(file.FullName, string.Empty, MigrationKind.LooseLevel));
        }
        var backups = new DirectoryInfo(backupsPath);
        foreach (FileInfo file in backups.GetFiles())
        {
            token.ThrowIfCancellationRequested();
            operations.Add(new MigrationOperation(
                file.FullName, Path.Combine(legacyBackupPath, file.Name), MigrationKind.BackupFile));
        }
        foreach (DirectoryInfo directory in backups.GetDirectories())
        {
            token.ThrowIfCancellationRequested();
            MigrationKind kind = directory.GetFiles("*.zeeplevel").Length == 0
                ? MigrationKind.EmptyBackupDirectory
                : MigrationKind.BackupDirectory;
            operations.Add(new MigrationOperation(
                directory.FullName, Path.Combine(legacyBackupPath, directory.Name), kind));
        }
        return operations;
    }

    private static void MoveLooseLevel(FileInfo file)
    {
        string destination = Path.Combine(file.DirectoryName ?? string.Empty,
            Path.GetFileNameWithoutExtension(file.Name));
        int suffix = 1;
        while (Directory.Exists(destination))
            destination = Path.Combine(file.DirectoryName ?? string.Empty,
                Path.GetFileNameWithoutExtension(file.Name) + " -(" + suffix++ + ")-");
        Directory.CreateDirectory(destination);
        TryMove(file.FullName, Path.Combine(destination, file.Name));
        string thumbnail = Path.Combine(file.DirectoryName ?? string.Empty,
            Path.GetFileNameWithoutExtension(file.Name) + "_Thumbnail.jpg");
        if (File.Exists(thumbnail))
            TryMove(thumbnail, Path.Combine(destination, Path.GetFileName(thumbnail)));
    }

    private static void TryMove(string source, string destination)
    {
        try
        {
            if (File.Exists(source) && !File.Exists(destination))
                File.Move(source, destination);
        }
        catch (Exception)
        {
            // Preserve vanilla best-effort migration behavior.
        }
    }

    private static void TryMoveDirectory(string source, string destination)
    {
        try
        {
            if (Directory.Exists(source) && !Directory.Exists(destination))
                Directory.Move(source, destination);
        }
        catch (Exception)
        {
            // Preserve vanilla best-effort migration behavior.
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path);
        }
        catch (Exception)
        {
            // Preserve vanilla best-effort migration behavior.
        }
    }

    private static async Task LoadAndMigrateReplaysAsync(CancellationToken token)
    {
        ReplayManager manager = ReplayManager.Instance;
        var directory = (DirectoryInfo)ReplayDirectoryField!.GetValue(manager);
        Report(FastLoadProgressEventKind.StageStarted, FastLoadStage.Replays, 200, 1000,
            "Loading replay index");
        string indexPath = Path.Combine(directory.FullName, "Replays.json");
        Dictionary<string, ReplayManager.ReplayInfo> replays = await Task.Run(() =>
        {
            if (!File.Exists(indexPath))
                return new Dictionary<string, ReplayManager.ReplayInfo>();
            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, ReplayManager.ReplayInfo>>(
                           File.ReadAllText(indexPath))
                       ?? new Dictionary<string, ReplayManager.ReplayInfo>();
            }
            catch (Exception)
            {
                return new Dictionary<string, ReplayManager.ReplayInfo>();
            }
        }, token);
        token.ThrowIfCancellationRequested();
        ReplaysField!.SetValue(manager, replays);

        FileInfo[] legacy = await Task.Run(
            () => directory.GetFiles("*.zeeptime", SearchOption.TopDirectoryOnly), token);
        int parsedCount = 0;
        Task<List<LegacyReplayData>> parseTask = Task.Run(() =>
        {
            var parsed = new List<LegacyReplayData>(legacy.Length);
            foreach (FileInfo file in legacy)
            {
                token.ThrowIfCancellationRequested();
                if (LegacyReplayParser.TryRead(file, out LegacyReplayData replay) &&
                    !string.IsNullOrWhiteSpace(replay.UID))
                {
                    parsed.Add(replay);
                }
                Interlocked.Increment(ref parsedCount);
            }
            return parsed;
        }, token);
        while (!parseTask.IsCompleted)
        {
            int complete = Volatile.Read(ref parsedCount);
            Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.Replays,
                FastLoadProgressTracker.ScaleSegment(200, 350, complete, legacy.Length), 1000,
                FastLoadProgressTracker.FormatCount("Replays", complete, legacy.Length));
            await NextFrame();
        }
        List<LegacyReplayData> parsedReplays = await parseTask;
        var successful = new List<string>(parsedReplays.Count);
        bool changed = false;
        var mergeSlice = Stopwatch.StartNew();
        for (int index = 0; index < parsedReplays.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            LegacyReplayData replay = parsedReplays[index];
            successful.Add(replay.Path);
            if (replay.Time > 0.00001f && replay.UseTime &&
                (!replays.TryGetValue(replay.UID, out ReplayManager.ReplayInfo current) || replay.Time < current.Time))
            {
                List<WinCompare.SplitTime> splitTimes = replay.Splits
                    .Select(value => new WinCompare.SplitTime(value, 0f))
                    .ToList();
                replays[replay.UID] = new ReplayManager.ReplayInfo
                {
                    LevelUID = replay.UID,
                    Time = replay.Time,
                    Splits = WinCompare.GetSplitsFromSplitsList(splitTimes),
                    velocities = WinCompare.GetVelocityFromSplitsList(splitTimes),
                };
                changed = true;
            }
            Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.Replays,
                FastLoadProgressTracker.ScaleSegment(350, 450, index + 1, parsedReplays.Count), 1000,
                FastLoadProgressTracker.FormatCount(
                    "Replays", index + 1, parsedReplays.Count));
            if (SliceExpired)
            {
                ObserveMainThreadSlice(mergeSlice.Elapsed.TotalMilliseconds);
                await NextFrame();
                mergeSlice.Restart();
            }
        }
        ObserveMainThreadSlice(mergeSlice.Elapsed.TotalMilliseconds);

        if (changed)
        {
            string serialized = await Task.Run(() => JsonConvert.SerializeObject(replays, Formatting.Indented), token);
            await Task.Run(() => AtomicTextFile.Write(indexPath, serialized), token);
        }
        string oldDirectory = Directory.CreateDirectory(Path.Combine(directory.FullName, "Old")).FullName;
        await Task.Run(() =>
        {
            foreach (string path in successful)
                TryMove(path, Path.Combine(oldDirectory, Path.GetFileName(path)));
        }, token);
        Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.Replays, 450, 1000,
            legacy.Length == 0 ? "Replay index ready — no legacy replays" : "Replay migration complete");
    }

    private static async Task ConfigureLauncherRacersAsync(GameLoader? loader, CancellationToken token, bool applyAdventure = true)
    {
        Report(FastLoadProgressEventKind.StageStarted, FastLoadStage.Finalization, 650, 1000,
            loader == null ? "Preparing menu data" : "Configuring launcher racers");
        if (applyAdventure)
            PlayerManager.Instance.adventureCosmetics.IDsToCosmetics(ProgressionManager.Instance.GetAdventureCosmetics());
        int count = loader == null ? 0 : Math.Min(loader.launcherCars.Count, loader.launcherCharacters.Count);
        for (int index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            var cosmetics = new CosmeticsV16();
            CosmeticColor color = (CosmeticColor)CosmeticWardrobe.Instance.unlockedColor
                .ElementAt(UnityEngine.Random.Range(0, CosmeticWardrobe.Instance.unlockedColor.Count)).Value;
            cosmetics.color_rightLeg = cosmetics.color_rightArm = cosmetics.color_leftLeg =
                cosmetics.color_leftArm = cosmetics.color_body = color;
            cosmetics.hat = (HatValues)CosmeticWardrobe.Instance.unlockedHat
                .ElementAt(UnityEngine.Random.Range(0, CosmeticWardrobe.Instance.unlockedHat.Count)).Value;
            cosmetics.glasses = (HatValues)CosmeticWardrobe.Instance.unlockedGlasses
                .ElementAt(UnityEngine.Random.Range(0, CosmeticWardrobe.Instance.unlockedGlasses.Count)).Value;
            cosmetics.zeepkist = (Object_Soapbox)CosmeticWardrobe.Instance.unlockedZeepkist
                .ElementAt(UnityEngine.Random.Range(0, CosmeticWardrobe.Instance.unlockedZeepkist.Count)).Value;
            loader!.launcherCars[index].DoCarSetup(cosmetics, true, false, false);
            loader.launcherCharacters[index].DoCharacterSetup(cosmetics);
            Report(FastLoadProgressEventKind.ItemCompleted, FastLoadStage.Finalization,
                FastLoadProgressTracker.ScaleSegment(650, 1000, index + 1, count), 1000,
                FastLoadProgressTracker.FormatCount("Launcher", index + 1, count));
            if (SliceExpired) await NextFrame();
        }
        if (loader != null && !SkipIntroForLaunch)
            foreach (var character in loader.launcherCharacters)
                if (character.launcher != null) character.launcher.Launch();
        Report(FastLoadProgressEventKind.StageCompleted, FastLoadStage.Finalization, 1000, 1000,
            loader == null ? "Menu data ready" : "Launcher racers ready");
    }

    private static async Task ResumePresentationAsync(GameLoader loader)
    {
        _launchSceneHandle = loader.gameObject.scene.handle;
        CancellationToken token = LaunchToken;
        try
        {
            // Catalog/progression/replay/cosmetic registration already completed in IntroScene2.
            await ConfigureLauncherRacersAsync(loader, token, false);
            token.ThrowIfCancellationRequested();
            SetUi(loader, 1, string.Empty);
            loader.AnimateTheWhite(true, .2f, 0);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogWarning($"Intro presentation setup failed: {exception.Message}; entering menu.");
            EnterMenuWithoutIntro(false);
        }
        finally
        {
            if (loader != null && _launchSceneHandle == loader.gameObject.scene.handle)
                _launchSceneHandle = -1;
        }
    }

    private static void EnterMenuWithoutIntro(bool initializeInput)
    {
        if (initializeInput)
        {
            // Preserve PressAnyKeyToStartGame.Awake when its scene is intentionally never loaded.
            Rewired.ReInput.configuration.autoAssignJoysticks = false;
            var player = Rewired.ReInput.players.GetPlayer(0);
            player.isPlaying = true;
            for (int i = 1; i <= 4; i++) Rewired.ReInput.players.GetPlayer(i).isPlaying = false;
            foreach (Rewired.Controller controller in Rewired.ReInput.controllers.Controllers)
            {
                player.controllers.AddController(controller, true);
                Rewired.ReInput.players.GetSystemPlayer().controllers.AddController(controller, false);
            }
        }
        var manager = PlayerManager.Instance;
        bool joiningFriend = manager != null && manager.photoZeepkist != null &&
                             manager.photoZeepkist.AreJoiningAFriend();
        if (ConsolidatedLoadingView.Ready)
            ConsolidatedLoadingView.LoadDestination(SkipIntroPolicy.Destination(joiningFriend));
        else if (SceneManager.LoadSceneAsync(SkipIntroPolicy.Destination(joiningFriend)) == null)
            throw new InvalidOperationException("Menu scene load returned no operation.");
    }

    private static void SetUi(GameLoader? loader, float progress, string label)
    {
        if (loader == null)
        {
            ConsolidatedLoadingView.Show(.25f + .70f * progress, label);
            return;
        }
        var slider = (Slider)SliderField!.GetValue(loader);
        var status = (TMP_Text)StatusField!.GetValue(loader);
        slider.value = progress;
        status.enableWordWrapping = false;
        status.text = label;
    }

    private static void CancelLaunch()
    {
        _launchCancellation?.Cancel();
        LoadingRuntime.CancelPendingCacheLoad();
        _launchCancellation?.Dispose();
        _launchCancellation = null;
        _activeLoader = null;
        _bootstrap = null;
        Handoff.Reset();
        Rows.Reset();
        ConsolidatedLoadingView.Release();
        _progressCallback = null;
        _running = false;
        _launchSceneHandle = -1;
        StageTimers.Clear();
        ProgressEvent = null;
        foreach (FrameWaiter waiter in FrameWaiters)
            waiter.Completion.TrySetCanceled();
        FrameWaiters.Clear();
    }

    private static void PumpFrameWaiters()
    {
        int frame = Time.frameCount;
        for (int index = FrameWaiters.Count - 1; index >= 0; index--)
        {
            FrameWaiter waiter = FrameWaiters[index];
            if (waiter.RequestedFrame >= frame)
                continue;
            FrameWaiters.RemoveAt(index);
            waiter.Completion.TrySetResult(true);
        }
    }

    private readonly struct FrameWaiter
    {
        public FrameWaiter(int requestedFrame, TaskCompletionSource<bool> completion)
        {
            RequestedFrame = requestedFrame;
            Completion = completion;
        }

        public int RequestedFrame { get; }
        public TaskCompletionSource<bool> Completion { get; }
    }

    private readonly struct MigrationOperation
    {
        public MigrationOperation(string source, string destination, MigrationKind kind)
        {
            Source = source;
            Destination = destination;
            Kind = kind;
        }

        public string Source { get; }
        public string Destination { get; }
        public MigrationKind Kind { get; }
    }

    private enum MigrationKind
    {
        LooseLevel,
        BackupFile,
        BackupDirectory,
        EmptyBackupDirectory,
    }

}

internal static class FastGameLoadPatches
{
    public static bool GameLoaderPrefix(GameLoader __instance)
        => FastGameLoadRuntime.BeginLoadingPrefix(__instance);

    public static bool LevelCatalogPrefix(
        LevelManager __instance,
        UnityAction<float, string> callback,
        ref Task __result)
        => FastCatalogLoader.Prefix(__instance, callback, ref __result);

    public static bool StartupFoldersPrefix(OnStartupCopyZeepkistFolder __instance)
        => FastGameLoadRuntime.PrepareStartupFolders(__instance);

    public static void PlayerManagerAwakePostfix(PlayerManager __instance)
        => FastGameLoadRuntime.PreSizePlayerStrings(__instance);

    public static void PlayerStartDelayedPostfix(ref System.Collections.IEnumerator __result)
        => __result = FastProgressionLoader.WrapPlayerStart(__result);

    public static bool ProgressionLoadPrefix()
        => FastProgressionLoader.PrefixLoadProgression();

    public static bool IntroSceneUpdatePrefix(LoadIntroScene2 __instance)
        => BootSceneLoadRuntime.Update(__instance);
}
