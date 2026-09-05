using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using I2.Loc;
using Newtonsoft.Json;
using Steamworks;
using Steamworks.Data;
using Steamworks.Ugc;
using UnityEngine;
using UnityEngine.Events;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class FastCatalogLoader
{
    private static readonly FieldInfo LevelDictionaryField = RequiredField(typeof(LevelManager), "LevelDictionary");
    private static readonly FieldInfo OverviewDirectoryField = RequiredField(typeof(LevelManager), "OverviewDirectory");
    private static readonly FieldInfo AdventureDirectoryField = RequiredField(typeof(LevelManager), "AdventureDirectory");
    private static readonly FieldInfo LocalDirectoryField = RequiredField(typeof(LevelManager), "LocalDirectory");
    private static readonly FieldInfo WorkshopDirectoryField = RequiredField(typeof(LevelManager), "WorkshopDirectory");
    private static readonly FieldInfo WorkshopAuthorDirectoryField = RequiredField(typeof(LevelManager), "WorkshopAuthorDirectory");
    private static readonly FieldInfo AuthorDirectoriesField = RequiredField(typeof(LevelManager), "AuthorDirectories");
    private static readonly FieldInfo GlobalWorkshopDirectoryField = RequiredField(typeof(LevelManager), "globalWorkshopDir");
    private static readonly FieldInfo AllAdventureLevelsField = RequiredField(typeof(LevelManager), "AllAdventureLevels");
    private static readonly FieldInfo WorkshopInfoField = RequiredField(typeof(WorkshopManager), "WorkshopInfoDictionary");
    private static readonly SemaphoreSlim SteamQuerySlots =
        new SemaphoreSlim(FastGameLoadPolicy.MaxSteamRequestsInFlight, FastGameLoadPolicy.MaxSteamRequestsInFlight);

    private static bool _forceVanilla;

    public static async Task LoadWithFallbackAsync(
        LevelManager manager,
        UnityAction<float, string> callback,
        CancellationToken token)
    {
        try
        {
            await LoadAsync(manager, callback, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogWarning(
                $"Fast game load catalog failed; restoring vanilla loader: {exception.GetBaseException().Message}");
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.Fallback,
                FastLoadStage.CatalogAcquisition,
                0,
                0,
                "Fast catalog failed — using vanilla level loading");
            _forceVanilla = true;
            try
            {
                await manager.LoadAllLevels(callback);
            }
            finally
            {
                _forceVanilla = false;
            }
        }
    }

    public static bool Prefix(
        LevelManager __instance,
        UnityAction<float, string> callback,
        ref Task __result)
    {
        if (_forceVanilla || FastGameLoadRuntime.VanillaFallbackActive ||
            !FastGameLoadRuntime.CatalogOwnershipActive ||
            !FastGameLoadRuntime.IsEnabledForLaunch || !FastGameLoadRuntime.ModuleAvailable)
            return true;

        __result = LoadWithFallbackAsync(__instance, callback, FastGameLoadRuntime.LaunchToken);
        return false;
    }

    private static async Task LoadAsync(
        LevelManager manager,
        UnityAction<float, string> callback,
        CancellationToken token)
    {
        var totalTimer = Stopwatch.StartNew();
        MetadataCache cache = await LoadingRuntime.GetCacheAsync();
        token.ThrowIfCancellationRequested();

        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.Discovery,
            0,
            1,
            "Discovering local and Workshop files");

        List<InstalledWorkshopItem> workshopItems = await GetInstalledWorkshopItemsAsync(token);
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageCompleted,
            FastLoadStage.Discovery,
            1,
            1,
            $"Discovered {workshopItems.Count} installed Workshop items");
        string localRoot = ZeepkistFolders.GetLevelsFolder().FullName;
        var scan = new ScanState();
        var workshopDiscoveryReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ScanResult> scanTask = Task.Run(
            () => ScanFiles(
                localRoot, workshopItems, cache, scan, workshopDiscoveryReady, token),
            token);
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.CatalogAcquisition,
            0,
            1,
            "Reading fingerprints and level metadata");
        Task<SteamQueryResult> steamTask = QueryMissingWorkshopItemsAsync(
            workshopItems, workshopDiscoveryReady.Task, token);

        AdventureCatalog adventureCatalog = await BuildAdventureCatalogAsync(manager, token);

        while (!scanTask.IsCompleted || !steamTask.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            int total = Math.Max(1, Volatile.Read(ref scan.Total));
            int complete = Math.Min(total, Volatile.Read(ref scan.Completed));
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogAcquisition,
                complete,
                total,
                $"Reading level metadata — {Volatile.Read(ref scan.CacheHits)} cached, " +
                $"{Volatile.Read(ref scan.CacheMisses)} parsed");
            await FastGameLoadRuntime.NextFrame();
        }

        ScanResult scanned = await scanTask;
        SteamQueryResult queried = await steamTask;
        token.ThrowIfCancellationRequested();

        var metadataById = new Dictionary<ulong, WorkshopMetadata>();
        var reconcileSlice = Stopwatch.StartNew();
        foreach (InstalledWorkshopItem item in workshopItems)
        {
            WorkshopMetadata? metadata = item.CachedMetadata;
            if (metadata == null)
                queried.Metadata.TryGetValue(item.Id, out metadata);
            if (metadata == null)
                continue;
            if (scanned.MetadataAuthors.TryGetValue(item.Id, out string author) && !string.IsNullOrWhiteSpace(author))
                metadata.Author = author;
            metadataById[item.Id] = metadata;
            cache.CaptureWorkshop(item.Directory, metadata);
            if (reconcileSlice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(reconcileSlice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                reconcileSlice.Restart();
            }
        }
        FastGameLoadRuntime.ObserveMainThreadSlice(reconcileSlice.Elapsed.TotalMilliseconds);

        if (queried.TimedOutBatches > 0 || queried.FailedBatches > 0)
        {
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.Warning,
                FastLoadStage.CatalogAcquisition,
                scanned.Levels.Count,
                scanned.Levels.Count,
                $"Workshop details incomplete — {queried.TimedOutBatches} timed out, {queried.FailedBatches} failed");
            PerformanceRuntime.Logger.LogWarning(
                $"Fast game load omitted Workshop items without valid cached metadata: " +
                $"{queried.TimedOutBatches} timed-out batches, {queried.FailedBatches} failed batches.");
        }

        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageCompleted,
            FastLoadStage.CatalogAcquisition,
            1,
            1,
            $"Metadata ready — {scanned.Levels.Count} valid levels");
        await RegisterCatalogAsync(manager, localRoot, workshopItems, metadataById, scanned, adventureCatalog, token);
        try
        {
            await PersistCachesAsync(manager, cache, workshopItems, metadataById, scanned, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.Warning,
                FastLoadStage.Finalization,
                650,
                1000,
                "Catalog ready — cache persistence failed");
            PerformanceRuntime.Logger.LogWarning(
                $"Fast game load cache persistence failed: {exception.GetBaseException().Message}");
        }
        _ = RefreshWorkshopMetadataAfterMenuAsync(workshopItems, cache, token);

        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Finalization,
            650,
            1000,
            "Level catalog ready");
        PerformanceRuntime.Logger.LogInfo(
            $"Fast game load catalog: {scanned.Levels.Count} files, {scan.CacheHits} cache hits, " +
            $"{scan.CacheMisses} parsed, {metadataById.Count}/{workshopItems.Count} Workshop items, " +
            $"{queried.BatchCount} Steam batches, {totalTimer.Elapsed.TotalMilliseconds:F0} ms.");
    }

    private static async Task<AdventureCatalog> BuildAdventureCatalogAsync(
        LevelManager manager,
        CancellationToken token)
    {
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.StartupData,
            850,
            1000,
            "Registering adventure levels");
        var collection = (LevelCollectionScriptableObject)AllAdventureLevelsField.GetValue(manager);
        var directory = new DirectoryOrLevel
        {
            dirName = Translate("Menu/AdventureLevels", "Adventure Levels"),
        };
        var levels = new Dictionary<string, LevelScriptableObject>(StringComparer.Ordinal);
        var json = new Dictionary<string, v15LevelJSON>(StringComparer.Ordinal);
        int total = collection.Levels.Count;
        var slice = Stopwatch.StartNew();
        for (int index = 0; index < total; index++)
        {
            token.ThrowIfCancellationRequested();
            LevelScriptableObject level = collection.Levels[index];
            if (!levels.ContainsKey(level.UID))
            {
                directory.contents.Add(new DirectoryOrLevel
                {
                    isLevel = true,
                    parent = directory,
                    UID = level.UID,
                });
                levels.Add(level.UID, level);
                if (level.useLevelV15Data)
                    json[level.UID] = PlayerManager.Instance.loader.GetLevelJSON(level.GetV15LevelData());
            }
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.StartupData,
                FastLoadProgressTracker.ScaleSegment(850, 1000, index + 1, total),
                1000,
                FastLoadProgressTracker.FormatCount("Registering adventure levels", index + 1, total));
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
        }
        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageCompleted,
            FastLoadStage.StartupData,
            1000,
            1000,
            "Startup data ready");
        return new AdventureCatalog(directory, levels, json);
    }

    private static async Task<List<InstalledWorkshopItem>> GetInstalledWorkshopItemsAsync(CancellationToken token)
    {
        var result = new List<InstalledWorkshopItem>();
        if (!SteamManager.Initialized)
            return result;

        uint expected = SteamUGC.GetNumSubscribedItems();
        var ids = new PublishedFileId[expected];
        uint actual = SteamUGC.GetSubscribedItems(ids, expected);
        var slice = Stopwatch.StartNew();
        for (int index = 0; index < actual && index < ids.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            ulong id = ids[index].Value;
            string directory = new Item(ids[index]).Directory;
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            result.Add(new InstalledWorkshopItem(index, id, directory, null));
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.Discovery,
                index + 1,
                (int)actual,
                $"Resolving installed Workshop paths — {index + 1}/{actual}");
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
        }
        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        return result;
    }

    private static ScanResult ScanFiles(
        string localRoot,
        List<InstalledWorkshopItem> workshopItems,
        MetadataCache cache,
        ScanState state,
        TaskCompletionSource<bool> workshopDiscoveryReady,
        CancellationToken token)
    {
        var result = new ScanResult();
        string[] localFiles = Directory.Exists(localRoot)
            ? Directory.GetFiles(localRoot, "*.zeeplevel", SearchOption.AllDirectories)
            : Array.Empty<string>();
        var workshopFiles = new List<KeyValuePair<InstalledWorkshopItem, string[]>>(workshopItems.Count);
        int total = localFiles.Length;
        try
        {
            foreach (InstalledWorkshopItem item in workshopItems)
            {
                token.ThrowIfCancellationRequested();
                if (cache.TryGetWorkshop(item.Id, item.Directory, out WorkshopMetadata cachedMetadata))
                    item.CachedMetadata = cachedMetadata;
                string[] files;
                try
                {
                    files = Directory.GetFiles(item.Directory, "*.zeeplevel", SearchOption.AllDirectories);
                }
                catch (Exception)
                {
                    files = Array.Empty<string>();
                }
                workshopFiles.Add(new KeyValuePair<InstalledWorkshopItem, string[]>(item, files));
                total += files.Length;

                try
                {
                    string metadataPath = Path.Combine(item.Directory, "metadata.json");
                    if (File.Exists(metadataPath))
                    {
                        WorkshopMetadataFile? itemMetadata = JsonConvert.DeserializeObject<WorkshopMetadataFile>(
                            File.ReadAllText(metadataPath));
                        string? author = itemMetadata?.Author;
                        if (!string.IsNullOrWhiteSpace(author))
                            result.MetadataAuthors[item.Id] = author!;
                    }
                }
                catch (Exception)
                {
                    // Workshop author is optional. Steam owner remains available.
                }
            }
        }
        finally
        {
            workshopDiscoveryReady.TrySetResult(true);
        }

        Volatile.Write(ref state.Total, total);
        int sequence = 0;
        foreach (string path in localFiles)
            ParseOne(path, 0, localRoot, sequence++, cache, state, result, token);
        foreach (KeyValuePair<InstalledWorkshopItem, string[]> pair in workshopFiles)
        {
            foreach (string path in pair.Value)
                ParseOne(path, pair.Key.Id, pair.Key.Directory, sequence++, cache, state, result, token);
        }
        return result;
    }

    private static void ParseOne(
        string path,
        ulong workshopId,
        string root,
        int sequence,
        MetadataCache cache,
        ScanState state,
        ScanResult result,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        var readableFile = new FileInfo(ZeepkistFolders.ConvertToLongPath(file.FullName));
        bool cacheHit = cache.TryGet(readableFile, out RawLevelMetadata metadata);
        if (cacheHit)
        {
            Interlocked.Increment(ref state.CacheHits);
        }
        else
        {
            Interlocked.Increment(ref state.CacheMisses);
            if (!LevelMetadataParser.TryRead(readableFile, true, out metadata))
            {
                Interlocked.Increment(ref state.Completed);
                return;
            }
            cache.Capture(readableFile, metadata);
        }

        if (!metadata.LoadingFailed && !string.IsNullOrWhiteSpace(metadata.UID))
            result.Levels.Add(new ParsedLevel(sequence, file.FullName, root, workshopId, metadata));
        Interlocked.Increment(ref state.Completed);
    }

    private static async Task<SteamQueryResult> QueryMissingWorkshopItemsAsync(
        List<InstalledWorkshopItem> items,
        Task workshopDiscoveryTask,
        CancellationToken token)
    {
        await workshopDiscoveryTask;
        token.ThrowIfCancellationRequested();
        var missing = new List<PublishedFileId>();
        foreach (InstalledWorkshopItem item in items)
        {
            if (item.CachedMetadata == null)
                missing.Add((PublishedFileId)item.Id);
        }

        var result = new SteamQueryResult
        {
            BatchCount = FastGameLoadPolicy.BatchCount(missing.Count, FastGameLoadPolicy.SteamBatchSize),
        };
        for (int batch = 0; batch < result.BatchCount; batch += FastGameLoadPolicy.MaxSteamRequestsInFlight)
        {
            token.ThrowIfCancellationRequested();
            var inFlight = new List<Task<SteamBatchResult>>(FastGameLoadPolicy.MaxSteamRequestsInFlight);
            for (int offset = 0; offset < FastGameLoadPolicy.MaxSteamRequestsInFlight; offset++)
            {
                int currentBatch = batch + offset;
                int start = currentBatch * FastGameLoadPolicy.SteamBatchSize;
                if (start >= missing.Count)
                    break;
                int count = Math.Min(FastGameLoadPolicy.SteamBatchSize, missing.Count - start);
                PublishedFileId[] ids = missing.GetRange(start, count).ToArray();
                inFlight.Add(QueryBatchWithTimeoutAsync(ids, currentBatch + 1, result.BatchCount, token));
            }

            SteamBatchResult[] completed = await Task.WhenAll(inFlight);
            bool stopAfterTimeout = false;
            foreach (SteamBatchResult batchResult in completed)
            {
                if (batchResult.TimedOut)
                {
                    result.TimedOutBatches++;
                    stopAfterTimeout = true;
                }
                else if (batchResult.Failed)
                    result.FailedBatches++;
                foreach (KeyValuePair<ulong, WorkshopMetadata> pair in batchResult.Metadata)
                    result.Metadata[pair.Key] = pair.Value;
            }
            if (stopAfterTimeout)
            {
                int unstarted = Math.Max(0, result.BatchCount - batch - completed.Length);
                result.TimedOutBatches += unstarted;
                break;
            }
        }
        return result;
    }

    private static async Task<SteamBatchResult> QueryBatchWithTimeoutAsync(
        PublishedFileId[] ids,
        int batch,
        int totalBatches,
        CancellationToken token)
    {
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.CatalogAcquisition,
            0,
            1,
            $"Waiting for Steam Workshop details — batch {batch}/{totalBatches}");
        Task<SteamBatchResult> query = QueryBatchAsync(ids, token);
        Task timeout = Task.Delay(TimeSpan.FromSeconds(15), token);
        if (await Task.WhenAny(query, timeout) != query)
        {
            token.ThrowIfCancellationRequested();
            _ = query.ContinueWith(
                failed => _ = failed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return new SteamBatchResult { TimedOut = true };
        }
        try
        {
            return await query;
        }
        catch (Exception)
        {
            return new SteamBatchResult { Failed = true };
        }
    }

    private static async Task<SteamBatchResult> QueryBatchAsync(
        PublishedFileId[] ids,
        CancellationToken token)
    {
        await SteamQuerySlots.WaitAsync(token);
        try
        {
            var output = new SteamBatchResult();
            ResultPage? page = await Query.All
                .WithFileId(ids)
                .WithLongDescription(false)
                .AllowCachedResponse(300)
                .GetPageAsync(1);
            if (!page.HasValue)
            {
                output.Failed = true;
                return output;
            }

            ResultPage value = page.Value;
            try
            {
                var slice = Stopwatch.StartNew();
                foreach (Item item in value.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string directory = item.Directory;
                    if (string.IsNullOrWhiteSpace(directory))
                        continue;
                    var metadata = new WorkshopMetadata
                    {
                        ItemId = item.Id.Value,
                        Name = item.Title ?? string.Empty,
                        PreviewUrl = item.PreviewImageUrl ?? string.Empty,
                        AuthorSteamId = item.Owner.Id,
                        AuthorSteamName = item.Owner.Name ?? string.Empty,
                    };
                    if (!string.IsNullOrWhiteSpace(metadata.Name))
                        output.Metadata[metadata.ItemId] = metadata;
                    if (slice.Elapsed.TotalMilliseconds >= 4)
                    {
                        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                        await FastGameLoadRuntime.NextFrame();
                        slice.Restart();
                    }
                }
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
            }
            finally
            {
                value.Dispose();
            }
            return output;
        }
        finally
        {
            SteamQuerySlots.Release();
        }
    }

    private static async Task RefreshWorkshopMetadataAfterMenuAsync(
        List<InstalledWorkshopItem> installed,
        MetadataCache cache,
        CancellationToken token)
    {
        try
        {
            var directoryById = installed.ToDictionary(item => item.Id, item => item.Directory);
            var ids = installed.Select(item => (PublishedFileId)item.Id).ToList();
            for (int start = 0; start < ids.Count; start += FastGameLoadPolicy.SteamBatchSize)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(FastGameLoadPolicy.SteamBatchSize, ids.Count - start);
                SteamBatchResult refreshed = await QueryBatchAsync(
                    ids.GetRange(start, count).ToArray(), token);
                token.ThrowIfCancellationRequested();
                if (refreshed.Failed)
                    continue;

                WorkshopManager workshopManager = WorkshopManager.Instance;
                if (workshopManager == null)
                    return;
                var active = (Dictionary<ulong, WorkshopManager.WorkshopItemInfo>)
                    WorkshopInfoField.GetValue(workshopManager);
                foreach (KeyValuePair<ulong, WorkshopMetadata> pair in refreshed.Metadata)
                {
                    if (!directoryById.TryGetValue(pair.Key, out string directory))
                        continue;
                    WorkshopMetadata metadata = pair.Value;
                    if (active.TryGetValue(pair.Key, out WorkshopManager.WorkshopItemInfo current))
                    {
                        metadata.Author = current.author;
                        current.name = metadata.Name;
                        current.previewURL = metadata.PreviewUrl;
                        current.authorSteamID = metadata.AuthorSteamId;
                        current.authorSteamName = metadata.AuthorSteamName;
                    }
                    cache.CaptureWorkshop(directory, metadata);
                }
                await FastGameLoadRuntime.NextFrame();
            }
            await LoadingRuntime.FlushAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogWarning(
                $"Post-menu Workshop metadata refresh failed: {exception.GetBaseException().Message}");
        }
    }

    private static async Task RegisterCatalogAsync(
        LevelManager manager,
        string localRoot,
        List<InstalledWorkshopItem> workshopItems,
        Dictionary<ulong, WorkshopMetadata> metadataById,
        ScanResult scan,
        AdventureCatalog adventureCatalog,
        CancellationToken token)
    {
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.CatalogRegistration,
            0,
            1000,
            "Registering local and Workshop catalogs");
        var levels = new Dictionary<string, LevelScriptableObject>(adventureCatalog.Levels, StringComparer.Ordinal);
        var overview = new DirectoryOrLevel
        {
            dirName = Translate("Menu/OverviewFolder", "Overview"),
            isOverzicht = true,
        };
        DirectoryOrLevel adventure = adventureCatalog.Directory;
        adventure.parent = overview;
        var adventureUids = new HashSet<string>(
            adventure.contents.Where(entry => entry.isLevel).Select(entry => entry.UID),
            StringComparer.Ordinal);
        var local = NewDirectory(overview, Translate("Menu/LocalLevels", "Local Levels"), 0);
        local.isLocalLevels = true;
        var workshop = NewDirectory(overview, Translate("Menu/WorkshopLevels", "Workshop Levels"), 0);
        workshop.isWorkshopOverzicht = true;
        var authors = NewDirectory(overview, Translate("Menu/WorkshopLevelsByAuthors", "Workshop Levels by Author"), 0);
        authors.isWorkshopOverzicht = true;
        overview.contents.Add(adventure);
        overview.contents.Add(workshop);
        overview.contents.Add(authors);
        overview.contents.Add(local);

        var localDirectories = new Dictionary<string, DirectoryOrLevel>(StringComparer.OrdinalIgnoreCase);
        var itemDirectories = new Dictionary<ulong, DirectoryOrLevel>();
        var itemPathDirectories = new Dictionary<string, DirectoryOrLevel>(StringComparer.OrdinalIgnoreCase);
        var authorDirectories = new Dictionary<ulong, DirectoryOrLevel>();
        var workshopInfo = new Dictionary<ulong, WorkshopManager.WorkshopItemInfo>();
        var extendedItems = new List<ExtendedItem>();
        var createdLevels = new List<LevelScriptableObject>();
        var workshopAssociations = new List<WorkshopAssociation>();
        var pendingWorkshopUids = new HashSet<string>(StringComparer.Ordinal);
        bool committed = false;

        try
        {
            var slice = Stopwatch.StartNew();
            foreach (InstalledWorkshopItem item in workshopItems)
            {
                if (!metadataById.TryGetValue(item.Id, out WorkshopMetadata metadata))
                    continue;
                var root = NewDirectory(workshop, "workshop!! " + item.Id, item.Id);
                workshop.contents.Add(root);
                itemDirectories[item.Id] = root;
                workshopInfo[item.Id] = new WorkshopManager.WorkshopItemInfo
                {
                    name = metadata.Name,
                    author = metadata.Author,
                    previewURL = metadata.PreviewUrl,
                    authorSteamID = metadata.AuthorSteamId,
                    authorSteamName = metadata.AuthorSteamName,
                };
                extendedItems.Add(new ExtendedItem
                {
                    itemID = item.Id,
                    directory = item.Directory,
                    name = metadata.Name,
                    previewURL = metadata.PreviewUrl,
                    authorSteamID = metadata.AuthorSteamId,
                    authorSteamName = metadata.AuthorSteamName,
                    metadata_author = metadata.Author,
                });
                FastGameLoadRuntime.Report(
                    FastLoadProgressEventKind.ItemCompleted,
                    FastLoadStage.CatalogRegistration,
                    FastLoadProgressTracker.ScaleSegment(0, 100, extendedItems.Count, metadataById.Count),
                    1000,
                    FastLoadProgressTracker.FormatCount(
                        "Registering Workshop items", extendedItems.Count, metadataById.Count));
                if (slice.Elapsed.TotalMilliseconds >= 4)
                {
                    FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                    await FastGameLoadRuntime.NextFrame();
                    slice.Restart();
                }
            }
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogRegistration,
                100,
                1000,
                metadataById.Count == 0 ? "No Workshop items to register" : "Workshop items registered");

            List<ParsedLevel> ordered = scan.Levels;
            slice.Restart();
            for (int index = 0; index < ordered.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                ParsedLevel parsed = ordered[index];
                if (parsed.WorkshopId != 0 && !itemDirectories.ContainsKey(parsed.WorkshopId))
                    continue;

                var file = new FileInfo(parsed.Path);
                LevelScriptableObject level = LoadingRuntime.CreateLevel(file, parsed.Metadata);
                createdLevels.Add(level);
                level.WorkshopID = parsed.WorkshopId;
                DirectoryOrLevel parent = parsed.WorkshopId == 0
                    ? GetOrCreatePath(local, localRoot, ParentDirectory(file, localRoot), 0, localDirectories)
                    : GetOrCreatePath(
                        itemDirectories[parsed.WorkshopId],
                        parsed.Root,
                        ParentDirectory(file, parsed.Root),
                        parsed.WorkshopId,
                        itemPathDirectories);
                var leaf = new DirectoryOrLevel
                {
                    parent = parent,
                    isLevel = true,
                    URL = file.DirectoryName ?? string.Empty,
                    dirName = file.Directory?.Name ?? file.Name,
                    workshopID = parsed.WorkshopId,
                    UID = level.UID,
                };
                parent.contents.Add(leaf);

                if (!levels.ContainsKey(level.UID))
                {
                    levels.Add(level.UID, level);
                }
                else
                {
                    LevelScriptableObject existing = levels[level.UID];
                    if (parsed.WorkshopId != 0 && existing.WorkshopID == 0 &&
                        !adventureUids.Contains(level.UID) && pendingWorkshopUids.Add(level.UID))
                        workshopAssociations.Add(new WorkshopAssociation(existing, parsed.WorkshopId));
                    UnityEngine.Object.Destroy(level);
                }

                if (parsed.WorkshopId != 0 && metadataById.TryGetValue(parsed.WorkshopId, out WorkshopMetadata metadata))
                {
                    if (!authorDirectories.TryGetValue(metadata.AuthorSteamId, out DirectoryOrLevel author))
                    {
                        author = NewDirectory(authors, "workshop!! " + parsed.WorkshopId, parsed.WorkshopId);
                        author.ownerID = metadata.AuthorSteamId;
                        authorDirectories.Add(metadata.AuthorSteamId, author);
                        authors.contents.Add(author);
                    }
                    author.contents.Add(new DirectoryOrLevel
                    {
                        parent = author,
                        isLevel = true,
                        URL = file.DirectoryName ?? string.Empty,
                        dirName = file.Directory?.Name ?? file.Name,
                        workshopID = parsed.WorkshopId,
                        ownerID = metadata.AuthorSteamId,
                        UID = parsed.Metadata.UID,
                    });
                }

                FastGameLoadRuntime.Report(
                    FastLoadProgressEventKind.ItemCompleted,
                    FastLoadStage.CatalogRegistration,
                    FastLoadProgressTracker.ScaleSegment(100, 850, index + 1, ordered.Count),
                    1000,
                    $"Registering levels — {index + 1}/{ordered.Count}");
                if (slice.Elapsed.TotalMilliseconds >= 4)
                {
                    FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                    await FastGameLoadRuntime.NextFrame();
                    slice.Restart();
                }
            }
            FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogRegistration,
                850,
                1000,
                ordered.Count == 0 ? "No local or Workshop levels to register" : "Levels registered");

            slice.Restart();
            SortDirectoryContents(local);
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogRegistration,
                900,
                1000,
                "Sorted local level root");
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
            workshop.contents = workshop.contents
                .OrderBy(entry => metadataById[entry.workshopID].Name)
                .ToList();
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogRegistration,
                945,
                1000,
                "Sorted Workshop items");
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
            authors.contents = authors.contents
                .OrderBy(entry => metadataById[entry.workshopID].AuthorSteamName)
                .ToList();
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.CatalogRegistration,
                990,
                1000,
                "Directory sorting complete");

            LevelDictionaryField.SetValue(manager, levels);
            OverviewDirectoryField.SetValue(manager, overview);
            AdventureDirectoryField.SetValue(manager, adventure);
            LocalDirectoryField.SetValue(manager, local);
            WorkshopDirectoryField.SetValue(manager, workshop);
            WorkshopAuthorDirectoryField.SetValue(manager, authors);
            AuthorDirectoriesField.SetValue(manager, authorDirectories);
            GlobalWorkshopDirectoryField.SetValue(manager,
                workshopItems.Count == 0 ? null : new DirectoryInfo(workshopItems[0].Directory).Parent);
            WorkshopInfoField.SetValue(WorkshopManager.Instance, workshopInfo);
            manager.dictionaryOfAdventureJSONS.Clear();
            foreach (KeyValuePair<string, v15LevelJSON> pair in adventureCatalog.Json)
                manager.dictionaryOfAdventureJSONS.Add(pair.Key, pair.Value);
            manager.mostRecentGottenItems.Clear();
            manager.mostRecentGottenItems.AddRange(extendedItems);
            manager.missingItems.Clear();
            foreach (WorkshopAssociation association in workshopAssociations)
                association.Level.WorkshopID = association.WorkshopId;
            committed = true;
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.StageCompleted,
                FastLoadStage.CatalogRegistration,
                1,
                1,
                "Local and Workshop catalogs committed");
        }
        finally
        {
            if (!committed)
            {
                foreach (LevelScriptableObject level in createdLevels)
                {
                    if (level != null)
                        UnityEngine.Object.Destroy(level);
                }
            }
        }
    }

    private static async Task PersistCachesAsync(
        LevelManager manager,
        MetadataCache cache,
        List<InstalledWorkshopItem> installed,
        Dictionary<ulong, WorkshopMetadata> metadataById,
        ScanResult scan,
        CancellationToken token)
    {
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.StageStarted,
            FastLoadStage.Finalization,
            0,
            1000,
            "Writing level caches");
        string modCachePath = Path.Combine(
            BepInEx.Paths.ConfigPath,
            "ZeepCentraalPerformance",
            "level-metadata-cache.json");
        string vanillaCachePath = Path.Combine(ZeepkistFolders.GetTechnicalFolder().FullName, "workshop_cache.json");
        var vanilla = new ListOfCachedWorkshopLevels
        {
            amountOfItems = metadataById.Count,
            amountOfLevels = scan.Levels.Count(level => level.WorkshopId != 0 && metadataById.ContainsKey(level.WorkshopId)),
            workshopFolderPath = installed.Count == 0
                ? "idk lol"
                : new DirectoryInfo(installed[0].Directory).Parent?.FullName ?? "idk lol",
        };
        int cacheRows = metadataById.Count + vanilla.amountOfLevels;
        int completedRows = 0;
        var slice = Stopwatch.StartNew();
        foreach (InstalledWorkshopItem item in installed)
        {
            if (!metadataById.TryGetValue(item.Id, out WorkshopMetadata metadata))
                continue;
            vanilla.workshopItems.Add(new ExtendedItem
            {
                itemID = item.Id,
                directory = item.Directory,
                name = metadata.Name,
                previewURL = metadata.PreviewUrl,
                authorSteamID = metadata.AuthorSteamId,
                authorSteamName = metadata.AuthorSteamName,
                metadata_author = metadata.Author,
            });
            completedRows++;
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.Finalization,
                FastLoadProgressTracker.ScaleSegment(0, 350, completedRows, cacheRows),
                1000,
                FastLoadProgressTracker.FormatCount("Preparing cache records", completedRows, cacheRows));
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
        }
        foreach (ParsedLevel level in scan.Levels)
        {
            if (level.WorkshopId == 0 || !metadataById.TryGetValue(level.WorkshopId, out WorkshopMetadata metadata))
                continue;
            var file = new FileInfo(level.Path);
            vanilla.workshopLevels.Add(new CachedWorkshopLevel
            {
                name = file.Directory?.Name ?? file.Name,
                authorID = metadata.AuthorSteamId,
                path = file.DirectoryName ?? string.Empty,
                UID = level.Metadata.UID,
                WID = level.WorkshopId,
            });
            completedRows++;
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.Finalization,
                FastLoadProgressTracker.ScaleSegment(0, 350, completedRows, cacheRows),
                1000,
                FastLoadProgressTracker.FormatCount("Preparing cache records", completedRows, cacheRows));
            if (slice.Elapsed.TotalMilliseconds >= 4)
            {
                FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
                await FastGameLoadRuntime.NextFrame();
                slice.Restart();
            }
        }
        FastGameLoadRuntime.ObserveMainThreadSlice(slice.Elapsed.TotalMilliseconds);
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Finalization,
            350,
            1000,
            cacheRows == 0 ? "No Workshop cache records to write" : "Cache records prepared");

        Task writeTask = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            cache.Save(modCachePath);
            AtomicTextFile.Write(vanillaCachePath, JsonConvert.SerializeObject(vanilla, Formatting.Indented));
        }, token);
        while (!writeTask.IsCompleted)
        {
            FastGameLoadRuntime.Report(
                FastLoadProgressEventKind.ItemCompleted,
                FastLoadStage.Finalization,
                350,
                1000,
                "Persisting metadata and Workshop caches");
            await FastGameLoadRuntime.NextFrame();
        }
        await writeTask;
        FastGameLoadRuntime.Report(
            FastLoadProgressEventKind.ItemCompleted,
            FastLoadStage.Finalization,
            650,
            1000,
            "Metadata and Workshop caches persisted");
    }

    private static DirectoryOrLevel GetOrCreatePath(
        DirectoryOrLevel root,
        string rootPath,
        string targetPath,
        ulong workshopId,
        Dictionary<string, DirectoryOrLevel> cache)
    {
        string normalizedRoot = MetadataCache.NormalizePath(rootPath);
        string normalizedTarget = MetadataCache.NormalizePath(targetPath);
        if (string.Equals(normalizedRoot, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            return root;
        string rootedPrefix = normalizedRoot + Path.DirectorySeparatorChar;
        if (!normalizedTarget.StartsWith(rootedPrefix, StringComparison.OrdinalIgnoreCase))
            return root;
        if (cache.TryGetValue(normalizedTarget, out DirectoryOrLevel existing))
            return existing;

        string relative = normalizedTarget.Substring(normalizedRoot.Length)
            .Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        DirectoryOrLevel current = root;
        string currentPath = normalizedRoot;
        foreach (string segment in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            currentPath = Path.Combine(currentPath, segment);
            if (!cache.TryGetValue(currentPath, out DirectoryOrLevel next))
            {
                next = NewDirectory(current, segment, workshopId);
                next.URL = Path.GetDirectoryName(currentPath) ?? normalizedRoot;
                current.contents.Add(next);
                cache[currentPath] = next;
            }
            current = next;
        }
        return current;
    }

    private static string ParentDirectory(FileInfo file, string fallback)
    {
        string normalizedRoot = MetadataCache.NormalizePath(fallback);
        string normalizedDirectory = MetadataCache.NormalizePath(file.DirectoryName ?? fallback);
        if (string.Equals(normalizedDirectory, normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return normalizedRoot;
        string parent = MetadataCache.NormalizePath(file.Directory?.Parent?.FullName ?? fallback);
        return parent.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(parent, normalizedRoot, StringComparison.OrdinalIgnoreCase)
            ? parent
            : normalizedRoot;
    }

    private static DirectoryOrLevel NewDirectory(DirectoryOrLevel parent, string name, ulong workshopId)
        => new DirectoryOrLevel
        {
            parent = parent,
            isLevel = false,
            dirName = name,
            workshopID = workshopId,
            contents = new List<DirectoryOrLevel>(),
        };

    private static void SortDirectoryContents(DirectoryOrLevel directory)
    {
        directory.contents = directory.contents
            .OrderBy(entry => entry.isLevel)
            .ThenBy(entry => entry.dirName)
            .ToList();
    }

    private static FieldInfo RequiredField(Type type, string name)
        => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
           ?? throw new MissingFieldException(type.FullName, name);

    private static string Translate(string term, string fallback)
    {
        try
        {
            MethodInfo? method = typeof(LocalizationManager).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(candidate => candidate.Name == "GetTranslation" &&
                    candidate.GetParameters().Length > 0 &&
                    candidate.GetParameters()[0].ParameterType == typeof(string));
            if (method == null)
                return fallback;
            ParameterInfo[] parameters = method.GetParameters();
            var arguments = new object?[parameters.Length];
            arguments[0] = term;
            for (int index = 1; index < parameters.Length; index++)
                arguments[index] = parameters[index].HasDefaultValue
                    ? parameters[index].DefaultValue
                    : parameters[index].ParameterType.IsValueType
                        ? Activator.CreateInstance(parameters[index].ParameterType)
                        : null;
            return method.Invoke(null, arguments) as string ?? fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private sealed class ScanState
    {
        public int Total;
        public int Completed;
        public int CacheHits;
        public int CacheMisses;
    }

    private sealed class ScanResult
    {
        public readonly List<ParsedLevel> Levels = new List<ParsedLevel>();
        public readonly Dictionary<ulong, string> MetadataAuthors = new Dictionary<ulong, string>();
    }

    private sealed class ParsedLevel
    {
        public ParsedLevel(int sequence, string path, string root, ulong workshopId, RawLevelMetadata metadata)
        {
            Sequence = sequence;
            Path = path;
            Root = root;
            WorkshopId = workshopId;
            Metadata = metadata;
        }

        public int Sequence { get; }
        public string Path { get; }
        public string Root { get; }
        public ulong WorkshopId { get; }
        public RawLevelMetadata Metadata { get; }
    }

    private sealed class InstalledWorkshopItem
    {
        public InstalledWorkshopItem(int sequence, ulong id, string directory, WorkshopMetadata? cachedMetadata)
        {
            Sequence = sequence;
            Id = id;
            Directory = directory;
            CachedMetadata = cachedMetadata;
        }

        public int Sequence { get; }
        public ulong Id { get; }
        public string Directory { get; }
        public WorkshopMetadata? CachedMetadata { get; set; }
    }

    private sealed class AdventureCatalog
    {
        public AdventureCatalog(
            DirectoryOrLevel directory,
            Dictionary<string, LevelScriptableObject> levels,
            Dictionary<string, v15LevelJSON> json)
        {
            Directory = directory;
            Levels = levels;
            Json = json;
        }

        public DirectoryOrLevel Directory { get; }
        public Dictionary<string, LevelScriptableObject> Levels { get; }
        public Dictionary<string, v15LevelJSON> Json { get; }
    }

    private readonly struct WorkshopAssociation
    {
        public WorkshopAssociation(LevelScriptableObject level, ulong workshopId)
        {
            Level = level;
            WorkshopId = workshopId;
        }

        public LevelScriptableObject Level { get; }
        public ulong WorkshopId { get; }
    }

    private sealed class SteamQueryResult
    {
        public readonly Dictionary<ulong, WorkshopMetadata> Metadata = new Dictionary<ulong, WorkshopMetadata>();
        public int BatchCount;
        public int TimedOutBatches;
        public int FailedBatches;
    }

    private sealed class SteamBatchResult
    {
        public readonly Dictionary<ulong, WorkshopMetadata> Metadata = new Dictionary<ulong, WorkshopMetadata>();
        public bool TimedOut;
        public bool Failed;
    }

    private sealed class WorkshopMetadataFile
    {
        public string Author { get; set; } = string.Empty;
    }
}
