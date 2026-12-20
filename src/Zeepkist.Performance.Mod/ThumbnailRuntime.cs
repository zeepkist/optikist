using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ZeepCentraal.Optikist;

internal static class ThumbnailRuntime
{
    private sealed class ManagerState
    {
        public readonly InFlightRequests<string, Texture2D> Requests = new InFlightRequests<string, Texture2D>();
        public readonly Dictionary<string, ThumbnailFingerprint> Fingerprints = new Dictionary<string, ThumbnailFingerprint>();
        public readonly Dictionary<string, int> ValidationFrames = new Dictionary<string, int>();
        public readonly ThumbnailEvictionBatch Evictions = new ThumbnailEvictionBatch();
        public int EvictionFrame = -1;
        public readonly HashSet<string> Reserved = new HashSet<string>();
    }
    private sealed class PageState
    {
        public int Generation;
        public Coroutine? Coroutine;
        public readonly HashSet<string> PinnedUids = new HashSet<string>();
    }
    internal static readonly Type CachedType = typeof(ThumbnailManager).GetNestedType("CachedThumbnail", BindingFlags.NonPublic) ?? typeof(ThumbnailManager);
    private static readonly FieldInfo LevelCache = AccessTools.Field(typeof(ThumbnailManager), "LevelThumbnailCache");
    private static readonly FieldInfo WorkshopCache = AccessTools.Field(typeof(ThumbnailManager), "WorkshopThumbnailCache");
    private static readonly FieldInfo Bytes = AccessTools.Field(typeof(ThumbnailManager), "thumbnailBytesInUse");
    private static readonly FieldInfo Texture = AccessTools.Field(CachedType, "texture");
    private static readonly FieldInfo EntryBytes = AccessTools.Field(CachedType, "bytes");
    private static readonly FieldInfo LastUsed = AccessTools.Field(CachedType, "lastUsedTick");
    private static readonly Dictionary<ThumbnailManager, ManagerState> Managers = new Dictionary<ThumbnailManager, ManagerState>();
    private static readonly Dictionary<SelectNextLevelMenu, PageState> Pages = new Dictionary<SelectNextLevelMenu, PageState>();
    private static readonly List<Texture2D> Retired = new List<Texture2D>();
    private static readonly HashSet<Texture2D> Displayed = new HashSet<Texture2D>();
    private static readonly SemaphoreSlim FingerprintSlots = new SemaphoreSlim(2, 2);
    private static Action<SelectNextLevelMenu> ReloadNative = null!;
    private static Action<SelectNextLevelMenu>? _redrawNative;
    private static bool _reentry, _validated;
    private static int _lastRetiredCheck = -1;
    private static int _pinFrame = -1;
    private static bool Enabled => _validated && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableThumbnailOptimization;
    private static Func<object, Texture2D>? _texture;
    private static Func<object, int>? _entryBytes;
    private static Func<object, long>? _lastUsed;
    public static void Configure(bool validated) => _validated = validated;
    public static void Prepare()
    {
        var reload = PatchContractRuntime.Method(typeof(SelectNextLevelMenu), "ReloadImages", Type.EmptyTypes)
            ?? throw new MissingMethodException(PatchContractRuntime.LastError);
        ReloadNative = (Action<SelectNextLevelMenu>)reload.CreateDelegate(typeof(Action<SelectNextLevelMenu>));
        MethodInfo redraw = PatchContractRuntime.Method(typeof(SelectNextLevelMenu), "RedrawLevelSelectMenu", Type.EmptyTypes)
            ?? throw new MissingMethodException(PatchContractRuntime.LastError);
        // Private in the game, even though the reference package exposes it publicly.
        _redrawNative = (Action<SelectNextLevelMenu>)redraw.CreateDelegate(typeof(Action<SelectNextLevelMenu>));
        _texture = Getter<Texture2D>(Texture);
        _entryBytes = Getter<int>(EntryBytes);
        _lastUsed = Getter<long>(LastUsed);
    }
    private static Func<object, T> Getter<T>(FieldInfo field)
    {
        var method = new DynamicMethod("OptikistThumbnail_" + field.Name, typeof(T), new[] { typeof(object) }, typeof(ThumbnailRuntime).Module, true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, field.DeclaringType!);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        return (Func<object, T>)method.CreateDelegate(typeof(Func<object, T>));
    }

    private static ManagerState State(ThumbnailManager manager)
    {
        if (!Managers.TryGetValue(manager, out ManagerState state))
        { state = new ManagerState(); Managers.Add(manager, state); }
        return state;
    }
    private static PageState Page(SelectNextLevelMenu menu)
    {
        if (!Pages.TryGetValue(menu, out PageState state)) { state = new PageState(); Pages.Add(menu, state); }
        return state;
    }

    public static bool LevelPrefix(ThumbnailManager __instance, string leveluid, ref Task<Texture2D> __result)
    {
        if (!Enabled || _reentry || string.IsNullOrEmpty(leveluid)) return true;
        LevelManager.Instance.TryGetLevel(leveluid, out LevelScriptableObject level);
        if (level == null || string.IsNullOrWhiteSpace(level.Path)) return true;
        string path = Path.Combine(Path.GetDirectoryName(level.Path), level.Name + "_Thumbnail.jpg");
        ManagerState state = State(__instance);
        __result = state.Requests.GetOrStart("L/" + leveluid,
            () => Load(__instance, state, "L/" + leveluid, leveluid, path, false));
        return false;
    }

    public static void CacheLookupPostfix(ThumbnailManager __instance, string leveluid)
    {
        if (!Enabled || string.IsNullOrEmpty(leveluid)) return;
        ManagerState state = State(__instance);
        if (state.ValidationFrames.TryGetValue(leveluid, out int frame) && unchecked((uint)(Time.frameCount - frame)) < 60) return;
        state.ValidationFrames[leveluid] = Time.frameCount;
        // The cache-only API remains synchronous; validation is bounded background work.
        _ = __instance.GetLevelThumbnailAsync(leveluid);
    }

    public static bool WorkshopPrefix(ThumbnailManager __instance, ulong id, ref Task<Texture2D> __result)
    {
        if (!Enabled || _reentry) return true;
        LevelScriptableObject level = LevelManager.Instance.GetFirstWorkshopLevel(id);
        if (level == null || string.IsNullOrWhiteSpace(level.Path)) return true;
        string path = Path.Combine(Path.GetDirectoryName(level.Path), level.Name + "_Thumbnail.jpg");
        ManagerState state = State(__instance);
        __result = state.Requests.GetOrStart("W/" + id,
            () => Load(__instance, state, "W/" + id, id, path, true));
        return false;
    }

    private static async Task<Texture2D> Load(ThumbnailManager manager, ManagerState state,
        string requestKey, object cacheKey, string path, bool workshop)
    {
        state.Reserved.Add(requestKey);
        try
        {
            await FingerprintSlots.WaitAsync();
            ThumbnailFingerprint fingerprint;
            try { fingerprint = await Task.Run(() => ThumbnailFingerprint.Capture(path)); }
            finally { FingerprintSlots.Release(); }
            if (manager == null) return null!;
            var cache = (IDictionary)(workshop ? WorkshopCache : LevelCache).GetValue(manager);
            if (!state.Fingerprints.TryGetValue(requestKey, out ThumbnailFingerprint previous) || !previous.Equals(fingerprint))
                Remove(manager, cache, cacheKey);
            state.Fingerprints[requestKey] = fingerprint;
            Task<Texture2D> loading;
            _reentry = true;
            try { loading = workshop ? manager.GetWorkshopTextureAsync((ulong)cacheKey) : manager.GetLevelThumbnailAsync((string)cacheKey); }
            finally { _reentry = false; }
            Texture2D texture = await loading;
            if (manager == null)
            {
                if (texture != null) UnityEngine.Object.Destroy(texture);
                return null!;
            }
            return texture;
        }
        finally { state.Reserved.Remove(requestKey); }
    }

    private static void RefreshDisplayed()
    {
        if (_pinFrame == Time.frameCount) return;
        _pinFrame = Time.frameCount;
        Displayed.Clear();
        // Discovery is needed only for eviction or invalidation, never ordinary cache hits.
        foreach (RawImage image in UnityEngine.Object.FindObjectsOfType<RawImage>())
            if (image.isActiveAndEnabled && image.texture is Texture2D texture) Displayed.Add(texture);
        foreach (var page in Pages)
            if (page.Key != null && page.Key.isActiveAndEnabled)
                foreach (Texture2D texture in page.Key.textureList)
                    if (texture != null) Displayed.Add(texture);
    }

    private static bool Requested(ThumbnailManager manager, object key, bool workshop)
    {
        if (State(manager).Reserved.Contains((workshop ? "W/" : "L/") + key)) return true;
        if (workshop) return false;
        foreach (var page in Pages)
            if (page.Key != null && page.Key.isActiveAndEnabled && page.Value.PinnedUids.Contains((string)key)) return true;
        return false;
    }

    private static void Remove(ThumbnailManager manager, IDictionary cache, object key)
    {
        object? entry = cache[key];
        if (entry == null) return;
        cache.Remove(key);
        bool workshop = cache == (IDictionary)WorkshopCache.GetValue(manager);
        State(manager).Fingerprints.Remove((workshop ? "W/" : "L/") + key);
        if (!workshop) State(manager).ValidationFrames.Remove((string)key);
        Bytes.SetValue(manager, (long)Bytes.GetValue(manager) - _entryBytes!(entry));
        var texture = _texture!(entry);
        if (texture == null) return;
        RefreshDisplayed();
        if (Displayed.Contains(texture)) Retired.Add(texture);
        else UnityEngine.Object.Destroy(texture);
    }

    public static bool EvictPrefix(ThumbnailManager __instance, ref bool __result)
    {
        if (!Enabled) return true;
        RefreshDisplayed();
        var state = State(__instance);
        var batch = state.Evictions;
        var local = (IDictionary)LevelCache.GetValue(__instance);
        var workshop = (IDictionary)WorkshopCache.GetValue(__instance);
        if (state.EvictionFrame != Time.frameCount)
        {
            state.EvictionFrame = Time.frameCount;
            batch.Clear();
        }

        // Native code asks for one victim at a time. Revalidate each key before removal.
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                CollectVictims(__instance, local, false, batch);
                CollectVictims(__instance, workshop, true, batch);
            }
            while (batch.TryTake(out var item))
            {
                var cache = item.Workshop ? workshop : local;
                object? entry = cache[item.Key];
                if (entry == null || _lastUsed!(entry) != item.Used ||
                    !CanRemove(__instance, item.Key, item.Workshop, entry)) continue;
                Remove(__instance, cache, item.Key);
                __result = true;
                return false;
            }
        }
        __result = false;
        return false;
    }

    private static void CollectVictims(ThumbnailManager manager, IDictionary cache, bool workshop, ThumbnailEvictionBatch batch)
    {
        var iterator = cache.GetEnumerator();
        while (iterator.MoveNext())
        {
            object entry = iterator.Value!;
            long used = _lastUsed!(entry);
            if (!batch.Accepts(used)) continue;
            object key = iterator.Key;
            if (CanRemove(manager, key, workshop, entry)) batch.Consider(key, workshop, used);
        }
    }

    private static bool CanRemove(ThumbnailManager manager, object key, bool workshop, object entry)
    {
        Texture2D texture = _texture!(entry);
        return ThumbnailPolicy.CanEvict(texture != null && Displayed.Contains(texture), Requested(manager, key, workshop));
    }

    public static bool ReloadPrefix(SelectNextLevelMenu __instance)
    {
        if (!Enabled || ThumbnailManager.Instance == null) return true;
        PageState state = Page(__instance);
        state.Generation++;
        if (state.Coroutine != null) __instance.StopCoroutine(state.Coroutine);
        state.PinnedUids.Clear();
        for (int index = 0; index < __instance.textureList.Count; index++) __instance.textureList[index] = null!;
        _redrawNative!(__instance);
        state.Coroutine = __instance.StartCoroutine(LoadPage(__instance, 0, state, state.Generation));
        return false;
    }

    public static bool ImagePrefix(SelectNextLevelMenu __instance, int index, ref IEnumerator __result)
    {
        if (!Enabled || ThumbnailManager.Instance == null) return true;
        PageState state = Page(__instance);
        __result = LoadPage(__instance, index, state, state.Generation);
        return false;
    }

    private static IEnumerator LoadPage(SelectNextLevelMenu menu, int first, PageState state, int generation)
    {
        DirectoryOrLevel directory = menu.currentDirectory;
        int page = menu.currentPage;
        int count = menu.fileList.Count;
        var tasks = new Task<Texture2D>?[count];
        var completed = new bool[count];
        for (int index = Math.Max(0, first); index < count; index++)
        {
            int row = page * 10 + index - 1;
            if (row < 0 || row >= directory.contents.Count) { completed[index] = true; continue; }
            DirectoryOrLevel item = directory.contents[row];
            if (item.contents.Count > 0) item = item.contents[0];
            if (!item.isLevel || item.UID == null || !LevelManager.Instance.TryGetLevel(item.UID, out LevelScriptableObject level) ||
                level == null || level.UseAvonturenLevel) { completed[index] = true; continue; }
            state.PinnedUids.Add(item.UID);
            tasks[index] = ThumbnailManager.Instance.GetLevelThumbnailAsync(item.UID);
        }
        while (true)
        {
            if (menu == null || !ThumbnailPolicy.AcceptPage(generation, state.Generation, page, menu.currentPage,
                ReferenceEquals(directory, menu.currentDirectory), menu.isActiveAndEnabled)) yield break;
            bool pending = false, changed = false;
            for (int index = Math.Max(0, first); index < count; index++)
            {
                if (completed[index]) continue;
                Task<Texture2D>? task = tasks[index];
                if (task == null) { completed[index] = true; continue; }
                if (!task.IsCompleted) { pending = true; continue; }
                completed[index] = true;
                Texture2D? texture = null;
                try { texture = task.GetAwaiter().GetResult(); }
                catch (Exception exception) { PerformanceRuntime.Logger.LogWarning($"Thumbnail load failed: {exception.GetBaseException().Message}"); }
                if (index < menu.textureList.Count) menu.textureList[index] = texture!;
                changed = true;
            }
            if (changed) _redrawNative!(menu);
            if (!pending) break;
            yield return null;
        }
        state.Coroutine = null;
    }

    public static AsyncOperation? BeginCleanup()
        => Enabled && ThumbnailManager.Instance != null ? null : Resources.UnloadUnusedAssets();

    internal static bool HasRetired => Retired.Count != 0;

    public static void Tick()
    {
        foreach (ManagerState state in Managers.Values) state.Requests.RemoveCompleted();
        if (Retired.Count == 0 || (_pinFrame >= 0 && _lastRetiredCheck >= 0 &&
            unchecked((uint)(Time.frameCount - _lastRetiredCheck)) < 10)) return;
        _lastRetiredCheck = Time.frameCount;
        for (int index = Retired.Count - 1; index >= 0; index--)
        {
            RefreshDisplayed();
            Texture2D texture = Retired[index];
            if (texture != null && Displayed.Contains(texture)) continue;
            if (texture != null) UnityEngine.Object.Destroy(texture);
            Retired.RemoveAt(index);
        }
    }

    public static void OnOptionsChanged()
    {
        if (Enabled) return;
        foreach (var page in Pages)
        {
            page.Value.Generation++;
            page.Value.PinnedUids.Clear();
            if (page.Key == null) continue;
            if (page.Value.Coroutine != null) page.Key.StopCoroutine(page.Value.Coroutine);
            page.Value.Coroutine = null;
            if (page.Key.isActiveAndEnabled) ReloadNative(page.Key);
        }
    }

    public static void SceneUnloaded(Scene scene)
    {
        foreach (var page in Pages.ToArray())
            if (page.Key == null || page.Key.gameObject.scene == scene)
            { page.Value.Generation++; Pages.Remove(page.Key!); }
        foreach (var manager in Managers.Keys.ToArray())
            if (manager == null) Managers.Remove(manager!);
        _pinFrame = -1;
        Tick();
    }

    public static void Shutdown()
    {
        _validated = false;
        OnOptionsChanged();
        Pages.Clear(); Managers.Clear();
        _pinFrame = -1; Tick();
        Displayed.Clear(); _pinFrame = -1;
        if (Retired.Count != 0)
        {
            var cleanup = new GameObject("[Optikist Thumbnail Cleanup]");
            UnityEngine.Object.DontDestroyOnLoad(cleanup);
            cleanup.AddComponent<ThumbnailCleanupPump>();
        }
    }
}

internal sealed class ThumbnailCleanupPump : MonoBehaviour
{
    private void Update()
    {
        ThumbnailRuntime.Tick();
        if (!ThumbnailRuntime.HasRetired) Destroy(gameObject);
    }
}

internal static class ThumbnailPatches
{
    public static IEnumerable<CodeInstruction> BeginTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo unload = AccessTools.Method(typeof(Resources), nameof(Resources.UnloadUnusedAssets));
        if (code.Count(value => value.Calls(unload)) != 1)
            throw new InvalidOperationException("SelectNextLevelMenu.Begin: expected one unused-asset unload call.");
        foreach (CodeInstruction instruction in code)
            yield return instruction.Calls(unload) ? CodeInstruction.Call(typeof(ThumbnailRuntime), nameof(ThumbnailRuntime.BeginCleanup))
                .MoveLabelsFrom(instruction).MoveBlocksFrom(instruction) : instruction;
    }
}
