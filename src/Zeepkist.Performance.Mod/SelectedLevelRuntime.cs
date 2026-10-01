using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeepkistClient;

namespace ZeepCentraal.Optikist;

internal static class SelectedLevelRuntime
{
    private sealed class Snapshot
    {
        public string IoPath = string.Empty, Json = string.Empty, ReceivedName = string.Empty;
        public string[] Lines = Array.Empty<string>();
        public bool IsJson, Test, Received, SkipParse, EfficientAssembly, WriteJson, WriteLines;
    }
    private sealed class Prepared
    {
        public SelectedLevelData Data = null!;
        public FastLoadJsonResult<v15LevelJSON>? Parsed;
        public RawLevelMetadata? Metadata;
        public string ReceivedText = string.Empty;
    }
    private sealed class Entry
    {
        public SetupGame Setup = null!;
        public LevelScriptableObject GlobalIdentity = null!;
        public string GlobalUid = string.Empty, IoPath = string.Empty;
        public LevelScriptableObject Source = null!;
        public string SourceUid = string.Empty, LobbyUid = string.Empty, FinishSource = string.Empty;
        public Action Fallback = null!;
        public ManualLogSource Log = null!;
        public Task<Prepared> Work = null!;
        public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
        public SelectedLevelHandoff Handoff = null!;
        public int Generation;
        public bool Received, CopySource, OnlyFinish, ResolveAdventure = true, DrainFallback;
        public v15LevelJSON? Override;
    }
    private static readonly FastLoadWorkers Workers = new FastLoadWorkers(Environment.ProcessorCount);
    private static readonly Dictionary<SetupGame, SelectedLevelHandoff> Handoffs = new Dictionary<SetupGame, SelectedLevelHandoff>();
    private static readonly Dictionary<SetupGame, v15LevelJSON> Ready = new Dictionary<SetupGame, v15LevelJSON>();
    private static readonly List<Entry> Pending = new List<Entry>();
    private static readonly FieldInfo AdventureUidsField = AccessTools.Field(typeof(LevelManager), "adventureLevelUIDs");
    private static readonly FieldInfo JsonField = AccessTools.Field(typeof(SetupGame), "v15JSON");
    private static readonly FieldInfo DataField = AccessTools.Field(typeof(SetupGame), "v15data");
    private static readonly FieldInfo LinesField = AccessTools.Field(typeof(SetupGame), "lines");
    private static readonly FieldInfo UseJsonField = AccessTools.Field(typeof(SetupGame), "useV15Data");
    private static readonly FieldInfo DisabledField = AccessTools.Field(typeof(SetupGame), "isDisabled");
    private static readonly Action<SetupGame> Offline = (Action<SetupGame>)AccessTools.Method(typeof(SetupGame), "LoadOfflineLevel").CreateDelegate(typeof(Action<SetupGame>));
    private static readonly Func<SetupGame, bool> Online = (Func<SetupGame, bool>)AccessTools.Method(typeof(SetupGame), "TryToPrimeOnlineLevel").CreateDelegate(typeof(Func<SetupGame, bool>));
    private static readonly Action<SetupGame, string> Finish = (Action<SetupGame, string>)AccessTools.Method(typeof(SetupGame), "FinishLoading").CreateDelegate(typeof(Action<SetupGame, string>));
    private static readonly Action<SetupGame, string, string[], string> Received = (Action<SetupGame, string, string[], string>)
        AccessTools.Method(typeof(SetupGame), "OnLevelDataReceived").CreateDelegate(typeof(Action<SetupGame, string, string[], string>));
    private static bool _validated, _native;
    private static bool Enabled => _validated && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableSelectedLevelPreparation && JsonConvert.DefaultSettings == null;
    public static void Configure(bool validated) => _validated = validated;

    // GameLibs publicizes this field, but V18's runtime field remains private.
    // Keep its access out of normal Mod IL so Mono can JIT Tick before any work is queued.
    private static bool RegisteredAdventure(string uid)
        => ((HashSet<string>)AdventureUidsField.GetValue(LevelManager.Instance)).Contains(uid);

    private static bool CachedAdventure(string uid, out v15LevelJSON value)
    {
        value = null!;
        return !string.IsNullOrEmpty(uid) && LevelManager.Instance.dictionaryOfAdventureJSONS.TryGetValue(uid, out value);
    }

    private static Snapshot Capture(LevelScriptableObject source, bool skipParse, bool selectedAdventure = false)
    {
        if (source.resourcePathLevel && !string.IsNullOrWhiteSpace(source.Path))
            throw new NotSupportedException("Mixed file/resource level source retains vanilla loading.");
        var snapshot = new Snapshot
        {
            IoPath = selectedAdventure && skipParse ? string.Empty :
                string.IsNullOrWhiteSpace(source.Path) ? string.Empty : ZeepkistFolders.ConvertToLongPath(source.Path),
            Json = source.LevelDataV15,
            Lines = source.LevelData == null ? Array.Empty<string>() : (string[])source.LevelData.Clone(),
            IsJson = source.useLevelV15Data, Test = source.IsTestLevel, SkipParse = skipParse,
        };
        if (source.resourcePathLevel && !skipParse)
        {
            string resource = source.levelResourcePathV16;
            const string prefix = "Assets/Resources/";
            resource = resource.Substring(prefix.Length, resource.Length - prefix.Length - ".txt".Length);
            TextAsset asset = Resources.Load<TextAsset>(resource);
            if (asset == null) throw new IOException("Selected level resource is missing: " + resource);
            string text = asset.text;
            if (selectedAdventure)
            {
                bool registered = RegisteredAdventure(source.UID) && source.useLevelV15Data;
                bool format = source.LevelData == null ? true :
                    !string.IsNullOrEmpty(source.LevelDataV15) ? SelectedLevelData.IsJsonText(source.LevelDataV15) :
                    snapshot.Lines.Length != 0 ? SelectedLevelData.IsJsonText(snapshot.Lines[0]) : snapshot.IsJson;
                snapshot.IsJson = registered || format;
                if (snapshot.IsJson) { snapshot.Json = text; snapshot.WriteJson = true; }
                else { snapshot.Lines = text.Split('\n'); snapshot.WriteLines = true; }
            }
            else
            {
                snapshot.Json = text; snapshot.Lines = text.Split('\n');
                if (!string.IsNullOrEmpty(text)) snapshot.IsJson = SelectedLevelData.IsJsonText(text);
                snapshot.WriteJson = true; snapshot.WriteLines = true;
            }
        }
        return snapshot;
    }

    private static Entry Start(SetupGame setup, LevelScriptableObject source, Snapshot snapshot,
        Action fallback, string finishSource, bool copySource = false, string lobbyUid = "", v15LevelJSON? ready = null)
    {
        if (!Handoffs.TryGetValue(setup, out SelectedLevelHandoff handoff))
        { handoff = new SelectedLevelHandoff(); Handoffs.Add(setup, handoff); }
        foreach (Entry previous in Pending)
            if (ReferenceEquals(previous.Setup, setup)) { previous.DrainFallback = false; previous.Cancellation.Cancel(); }
        var entry = new Entry
        {
            Setup = setup, Source = source, SourceUid = source.UID, LobbyUid = lobbyUid,
            Fallback = fallback, FinishSource = finishSource, Log = PerformanceRuntime.Logger,
            Handoff = handoff, Generation = handoff.Begin(), Received = snapshot.Received,
            CopySource = copySource, Override = ready,
            GlobalIdentity = setup.GlobalLevel, GlobalUid = setup.GlobalLevel.UID, IoPath = snapshot.IoPath,
            ResolveAdventure = ready == null && !(source.resourcePathLevel && source.useLevelV15Data &&
                RegisteredAdventure(source.UID)) ,
        };
        CancellationToken token = entry.Cancellation.Token;
        // The closure contains only an immutable data snapshot and cancellation token.
        entry.Work = Workers.RunAsync(() => Prepare(snapshot, token), token);
        Pending.Add(entry);
        return entry;
    }

    private static Prepared Prepare(Snapshot snapshot, CancellationToken token)
    {
        var result = new Prepared();
        if (snapshot.Received)
        {
            string text;
            if (snapshot.EfficientAssembly) text = ReceivedLevelText.Join(snapshot.Lines, Environment.NewLine);
            else { text = string.Empty; foreach (string line in snapshot.Lines) text = text + line + Environment.NewLine; }
            result.ReceivedText = text;
            result.Data = new SelectedLevelData { IsJson = SelectedLevelData.IsJsonText(text), Json = text, Lines = snapshot.Lines };
            if (result.Data.IsJson) result.Metadata = ReadReceivedMetadata(text);
        }
        else
        {
            result.Data = SelectedLevelData.Read(snapshot.IoPath, snapshot.Json, snapshot.Lines, snapshot.IsJson, token);
            result.Data.WroteJson |= snapshot.WriteJson;
            result.Data.WroteLines |= snapshot.WriteLines;
        }
        token.ThrowIfCancellationRequested();
        if (!snapshot.SkipParse && (result.Data.IsJson || snapshot.Test)) result.Parsed = FastLoadJsonResult<v15LevelJSON>.ParsePure(result.Data.Json);
        token.ThrowIfCancellationRequested();
        return result;
    }

    private static RawLevelMetadata ReadReceivedMetadata(string text)
    {
        var metadata = new RawLevelMetadata { UID = null!, Author = null!, Collaborators = null!, OverrideAuthorName = null! };
        var json = new v15LevelJSON();
        try
        {
            using (var reader = new JsonTextReader(new StringReader(text)))
                json = JsonSerializer.Create(new JsonSerializerSettings { CheckAdditionalContent = true }).Deserialize<v15LevelJSON>(reader)!;
        }
        catch { metadata.LoadingFailed = true; metadata.Author = "json error"; }
        try
        {
            if (!metadata.LoadingFailed)
            {
                metadata.Author = json.author.name; metadata.Collaborators = json.author.collaborators;
                metadata.OverrideAuthorName = json.author.nameOverride;
            }
            metadata.UID = json.level.UID; metadata.IsValidated = json.medals.isLegit;
            metadata.TimeAuthor = json.medals.author; metadata.TimeGold = json.medals.gold;
            metadata.TimeSilver = json.medals.silver; metadata.TimeBronze = json.medals.bronze;
        }
        catch { metadata.LoadingFailed = true; }
        return metadata;
    }

    public static bool OfflinePrefix(SetupGame __instance)
    {
        if (!Enabled || _native) return true;
        LevelScriptableObject source = PlayerManager.Instance.adventureSelectedLevel ?? __instance.GlobalLevel;
        try
        {
            CachedAdventure(source.UID, out v15LevelJSON cached);
            Start(__instance, source, Capture(source, cached != null, PlayerManager.Instance.adventureSelectedLevel != null), () => Offline(__instance), "LoadOfflineLevel", ready: cached);
            return false;
        }
        catch (Exception exception) { PerformanceRuntime.Logger.LogWarning($"Selected level retains vanilla loading: {exception.GetBaseException().Message}"); return true; }
    }

    public static bool OnlinePrefix(SetupGame __instance, ref bool __result)
    {
        if (!Enabled || _native || ZeepkistNetwork.CurrentLobby == null || string.IsNullOrEmpty(ZeepkistNetwork.CurrentLobby.LevelUID)) return true;
        string uid = ZeepkistNetwork.CurrentLobby.LevelUID;
        if (!LevelManager.Instance.TryGetLevel(uid, out LevelScriptableObject source) || source == null) return true;
        try
        {
            CachedAdventure(uid, out v15LevelJSON cached);
            __instance.LevelLoadingUI.SetLoadingStatus(I2.Loc.LocalizationManager.GetTranslation("Online/Setup/UpdatingIndex"), "");
            __instance.LevelLoadingUI.SetSpinnerSpeed(150f);
            Start(__instance, source, Capture(source, cached != null), () => { if (Online(__instance)) Finish(__instance, "LoadOnlineLevel"); },
                "LoadOnlineLevel", true, uid, cached);
            __result = false; // This coordinator performs the eventual FinishLoading handoff.
            return false;
        }
        catch (Exception exception) { PerformanceRuntime.Logger.LogWarning($"Online level retains vanilla loading: {exception.GetBaseException().Message}"); return true; }
    }

    public static bool ReceivedPrefix(SetupGame __instance, string levelname, string[] levellines, string adventureUID)
    {
        if (!Enabled || _native) return true;
        if ((bool)DisabledField.GetValue(__instance)) return false;
        string[] packet = (string[])levellines.Clone();
        var snapshot = new Snapshot { Lines = packet, Received = true, ReceivedName = levelname,
            EfficientAssembly = PerformanceRuntime.Options.EnableReceivedLevelBuilder };
        Start(__instance, __instance.GlobalLevel, snapshot, () => Received(__instance, levelname, packet, adventureUID),
            "OnLevelDataReceived").FinishSource += " " + levelname;
        return false;
    }

    public static bool FinishPrefix(SetupGame __instance, string source)
    {
        if (!Enabled || _native || Ready.ContainsKey(__instance)) return true;
        bool test = __instance.GlobalLevel.IsTestLevel;
        if (!test && (!(bool)UseJsonField.GetValue(__instance) || JsonField.GetValue(__instance) != null)) return true;
        var snapshot = new Snapshot { Json = test ? __instance.GlobalLevel.LevelDataV15 : (string)DataField.GetValue(__instance),
            IsJson = true, Test = test };
        Entry entry = Start(__instance, __instance.GlobalLevel, snapshot, () => Finish(__instance, source), source);
        entry.OnlyFinish = true; entry.ResolveAdventure = false;
        return false;
    }

    public static void PrimePrepared(GeneralLevelLoader loader, GameMaster master, string text,
        SkyboxManager skybox, v15LevelJSON json, SetupGame setup)
    {
        if (Ready.TryGetValue(setup, out v15LevelJSON prepared)) json = prepared;
        loader.PrimeForGameplay_v15(master, text, skybox, json);
    }

    public static void Tick()
    {
        for (int index = Pending.Count - 1; index >= 0; index--)
        {
            Entry entry = Pending[index];
            if (!entry.Work.IsCompleted) continue;
            SetupGame setup = entry.Setup;
            if (setup == null || !setup.isActiveAndEnabled || (bool)DisabledField.GetValue(setup) || !entry.Handoff.IsCurrent(entry.Generation)) { Observe(entry); Pending.RemoveAt(index); continue; }
            if (entry.DrainFallback || !Enabled || entry.Work.IsFaulted || entry.Work.IsCanceled)
            { Fallback(entry); Pending.RemoveAt(index); continue; }
            try
            {
                Prepared prepared = entry.Work.GetAwaiter().GetResult();
                if (!ReferenceEquals(setup.GlobalLevel, entry.GlobalIdentity) || setup.GlobalLevel.UID != entry.GlobalUid ||
                    entry.Source == null || entry.Source.UID != entry.SourceUid)
                { entry.Handoff.Cancel(); Observe(entry); Pending.RemoveAt(index); continue; }
                if (entry.LobbyUid != string.Empty && (ZeepkistNetwork.CurrentLobby == null || ZeepkistNetwork.CurrentLobby.LevelUID != entry.LobbyUid))
                { entry.Handoff.Cancel(); Observe(entry); Pending.RemoveAt(index); continue; }
                string uid = entry.Received ? prepared.Metadata?.UID ?? string.Empty : entry.SourceUid;
                if (entry.ResolveAdventure && !string.IsNullOrEmpty(uid))
                {
                    entry.ResolveAdventure = false;
                    if (CachedAdventure(uid, out v15LevelJSON cached)) entry.Override = cached;
                    else if (RegisteredAdventure(uid) && LevelManager.Instance.TryGetLevel(uid, out LevelScriptableObject adventure) &&
                        adventure != null && adventure.useLevelV15Data)
                    {
                        string text = adventure.GetV15LevelData();
                        var snapshot = new Snapshot { Json = text, IsJson = true };
                        CancellationToken token = entry.Cancellation.Token;
                        // Retain raw data/metadata; replace only the prepared gameplay JSON after this second stage.
                        entry.Work = ParseAdventure(snapshot, prepared, token);
                        continue;
                    }
                }
                v15LevelJSON? json = entry.Override ?? prepared.Parsed?.Value;
                if (prepared.Parsed != null && entry.Override == null) Report(prepared.Parsed);
                if (!entry.OnlyFinish)
                {
                    if (entry.Received) ApplyReceived(entry, prepared);
                    else
                    {
                        if (entry.CopySource) setup.GlobalLevel.Copy(entry.Source);
                        LevelScriptableObject destination = entry.CopySource ? setup.GlobalLevel : entry.Source;
                        if (prepared.Data.WroteJson) destination.LevelDataV15 = prepared.Data.Json;
                        if (prepared.Data.WroteLines) destination.LevelData = prepared.Data.Lines;
                        destination.useLevelV15Data = prepared.Data.IsJson;
                        if (entry.IoPath != string.Empty) destination.Path = entry.IoPath;
                    }
                    if (entry.CopySource && setup.GlobalLevel.IsAdventureLevel)
                    { setup.GlobalLevel.IsAdventureLevel = false; setup.GlobalLevel.UseAvonturenLevel = true; }
                    UseJsonField.SetValue(setup, json != null || prepared.Data.IsJson);
                    DataField.SetValue(setup, prepared.Data.Json);
                    if (!prepared.Data.IsJson && json == null) LinesField.SetValue(setup, prepared.Data.Lines);
                    JsonField.SetValue(setup, json);
                }
                if (json != null)
                {
                    Ready[setup] = json;
                    if (!string.IsNullOrEmpty(uid) && RegisteredAdventure(uid))
                        LevelManager.Instance.dictionaryOfAdventureJSONS[uid] = json;
                }
                if (entry.Handoff.TryConsume(entry.Generation))
                {
                    _native = true;
                    try { Finish(setup, entry.FinishSource); }
                    finally { _native = false; Ready.Remove(setup); }
                }
                Observe(entry); Pending.RemoveAt(index);
            }
            catch (Exception exception)
            {
                entry.Log.LogWarning($"Selected level preparation restored vanilla loading: {exception.GetBaseException().Message}");
                Fallback(entry); Pending.RemoveAt(index);
            }
        }
    }

    private static async Task<Prepared> ParseAdventure(Snapshot snapshot, Prepared prepared, CancellationToken token)
    {
        Prepared adventure = await Workers.RunAsync(() => Prepare(snapshot, token), token);
        prepared.Parsed = adventure.Parsed;
        return prepared;
    }

    private static void ApplyReceived(Entry entry, Prepared prepared)
    {
        LevelScriptableObject raw;
        if (prepared.Metadata != null)
        {
            RawLevelMetadata metadata = prepared.Metadata;
            raw = ScriptableObject.CreateInstance<LevelScriptableObject>();
            raw.UID = metadata.UID; raw.Author = metadata.Author; raw.Collaborators = metadata.Collaborators;
            raw.OverrideAuthorName = metadata.OverrideAuthorName; raw.IsValidated = metadata.IsValidated;
            raw.TimeAuthor = metadata.TimeAuthor; raw.TimeGold = metadata.TimeGold; raw.TimeSilver = metadata.TimeSilver;
            raw.TimeBronze = metadata.TimeBronze; raw.loadingFailed = metadata.LoadingFailed;
            raw.LevelDataV15 = prepared.ReceivedText;
        }
        else
        {
            raw = GeneralLevelLoadStatic.ReadRawLevelDataForScriptableObject(prepared.ReceivedText, true, false, false, entry.FinishSource);
            raw.LevelData = prepared.Data.Lines;
        }
        raw.Name = entry.FinishSource.Substring("OnLevelDataReceived ".Length);
        entry.Setup.GlobalLevel.Copy(raw);
        UnityEngine.Object.Destroy(raw);
    }

    private static void Report(FastLoadJsonResult<v15LevelJSON> parsed)
    {
        foreach (string error in parsed.Errors) UnityEngine.Debug.Log(error);
        if (PlayerManager.Instance == null) return;
        if (parsed.Failed) PlayerManager.Instance.messenger.LogError("JSON Level Parsing Failed! Check player log!", 5f);
        else if (parsed.Errors.Count != 0) PlayerManager.Instance.messenger.Log("Warning: JSON Level Parsed With Errors! Check player log!", 5f);
    }

    private static void Observe(Entry entry)
    {
        if (entry.Work.IsFaulted) _ = entry.Work.Exception;
        entry.Cancellation.Dispose();
    }

    private static void Fallback(Entry entry)
    {
        if (entry.Handoff.TryConsume(entry.Generation))
        {
            _native = true;
            try { entry.Fallback(); }
            catch (Exception exception) { entry.Log.LogError($"Vanilla level loading failed: {exception.GetBaseException().Message}"); }
            finally { _native = false; Ready.Remove(entry.Setup); }
        }
        Observe(entry);
    }

    public static void CancelPrefix(SetupGame __instance)
    {
        if (Handoffs.TryGetValue(__instance, out SelectedLevelHandoff handoff)) handoff.Cancel();
        foreach (Entry entry in Pending)
            if (ReferenceEquals(entry.Setup, __instance)) { entry.DrainFallback = false; entry.Cancellation.Cancel(); }
        Ready.Remove(__instance);
        Handoffs.Remove(__instance);
    }

    public static void OnOptionsChanged()
    {
        if (Enabled) return;
        foreach (Entry entry in Pending) { entry.DrainFallback = true; entry.Cancellation.Cancel(); }
    }
    public static void SceneUnloaded(Scene scene)
    {
        foreach (SetupGame setup in Handoffs.Keys.ToArray())
            if (setup == null || setup.gameObject.scene == scene) CancelPrefix(setup!);
    }
    internal static bool HasPending => Pending.Count != 0;
    public static void Shutdown()
    {
        _validated = false;
        OnOptionsChanged(); Tick();
        if (Pending.Count != 0)
        {
            var drain = new GameObject("[Optikist Level Preparation Drain]");
            UnityEngine.Object.DontDestroyOnLoad(drain);
            drain.AddComponent<SelectedLevelDrainPump>();
        }
    }

    public static IEnumerable<CodeInstruction> FinishTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo prime = AccessTools.Method(typeof(GeneralLevelLoader), "PrimeForGameplay_v15");
        if (code.Count(value => value.Calls(prime)) != 2)
            throw new InvalidOperationException("SetupGame.FinishLoading: expected two v15 prime calls.");
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.Calls(prime))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return CodeInstruction.Call(typeof(SelectedLevelRuntime), nameof(PrimePrepared));
            }
            else yield return instruction;
        }
    }
}

internal sealed class SelectedLevelDrainPump : MonoBehaviour
{
    private void Update()
    {
        SelectedLevelRuntime.Tick();
        if (!SelectedLevelRuntime.HasPending) Destroy(gameObject);
    }
}
