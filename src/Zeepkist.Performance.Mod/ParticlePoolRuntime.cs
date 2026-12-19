using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class ParticlePoolRuntime
{
    private sealed class Entry
    {
        public GeneralParticles Owner = null!;
        public List<int> Native = null!;
        public readonly IndexedFifo<int> Free = new IndexedFifo<int>();
        public bool Managed, Failed, Warming;
        public int LastWarmFrame = -1;
    }
    private static readonly Dictionary<GeneralParticles, Entry> Entries = new Dictionary<GeneralParticles, Entry>();
    private static readonly List<Entry> Warming = new List<Entry>();
    private static readonly FieldInfo FreeField = AccessTools.Field(typeof(GeneralParticles), "freeParticles");
    private static AccessTools.FieldRef<GeneralParticles, List<int>> FreeList = null!;
    private static AccessTools.FieldRef<GeneralParticles, bool> Populating = null!;
    private static AccessTools.FieldRef<GeneralParticles, int> Current = null!;
    private static AccessTools.FieldRef<GeneralParticles, GameObject> Root = null!;

    internal static void Prepare()
    {
        FreeList = AccessTools.FieldRefAccess<GeneralParticles, List<int>>("freeParticles");
        Populating = AccessTools.FieldRefAccess<GeneralParticles, bool>("isPopulatingPool");
        Current = AccessTools.FieldRefAccess<GeneralParticles, int>("populatingPoolCurrentI");
        Root = AccessTools.FieldRefAccess<GeneralParticles, GameObject>("particleGameObject");
    }

    private static readonly ParticleWarmupBudget Budget = new ParticleWarmupBudget();
    private static int _cursor;
    private static bool _validated;
    private static bool Enabled => _validated && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableParticlePoolOptimization;
    public static void Configure(bool validated) => _validated = validated;

    private static Entry Get(GeneralParticles owner)
    {
        if (!Entries.TryGetValue(owner, out var entry))
        {
            entry = new Entry { Owner = owner, Native = FreeList(owner) };
            Entries.Add(owner, entry);
        }
        if (!entry.Managed) { entry.Free.Capture(entry.Native); entry.Managed = true; }
        return entry;
    }

    public static int Count(GeneralParticles owner) => Enabled ? Get(owner).Free.Count : FreeList(owner).Count;
    public static int Peek(GeneralParticles owner, int index) => Enabled ? Get(owner).Free.Peek(index) : FreeList(owner)[index];
    public static void Add(GeneralParticles owner, int index)
    {
        if (Enabled) Get(owner).Free.Add(index); else FreeList(owner).Add(index);
    }
    public static void RemoveAt(GeneralParticles owner, int index)
    {
        if (Enabled) Get(owner).Free.RemoveAt(index); else FreeList(owner).RemoveAt(index);
    }
    public static void Clear(GeneralParticles owner)
    {
        if (Entries.TryGetValue(owner, out var entry)) entry.Free.Clear();
        FreeList(owner).Clear();
    }

    public static void RestoreQueue(GeneralParticles owner)
    {
        if (Entries.TryGetValue(owner, out var entry) && entry.Managed)
        { entry.Free.Restore(entry.Native); entry.Managed = false; }
    }

    public static void AwakePostfix(GeneralParticles __instance)
    {
        if (!Enabled) return;
        Entry entry = Get(__instance);
        entry.Failed = false;
        RefreshWarmup(entry, Populating(__instance));
    }

    public static void RefreshWarmup(GeneralParticles owner)
    {
        if (!Enabled)
        {
            if (Entries.TryGetValue(owner, out var existing)) RemoveWarmup(existing);
            return;
        }
        Entry entry = Get(owner);
        RefreshWarmup(entry, Populating(owner));
    }

    private static void RefreshWarmup(Entry entry, bool populating)
    {
        if (entry.Failed || !populating) RemoveWarmup(entry);
        else if (!entry.Warming) { entry.Warming = true; Warming.Add(entry); }
    }

    private static void RemoveWarmup(Entry entry)
    {
        if (!entry.Warming) return;
        int index = Warming.IndexOf(entry);
        Warming.RemoveAt(index);
        if (index < _cursor) _cursor--;
        entry.Warming = false;
    }

    public static void DestroyPrefix(GeneralParticles __instance)
    {
        RestoreQueue(__instance);
        if (Entries.TryGetValue(__instance, out var entry)) RemoveWarmup(entry);
        Entries.Remove(__instance);
    }

    public static bool BeforeUpdate(GeneralParticles owner)
    {
        if (!Enabled) return true;
        Entry entry = Get(owner);
        bool populating = Populating(owner);
        RefreshWarmup(entry, populating);
        return entry.Failed || (!populating && entry.LastWarmFrame != Time.frameCount);
    }

    public static void Tick()
    {
        if (!Enabled || Warming.Count == 0) return;
        double Now() => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;
        double started = Now();
        Budget.Begin(Time.frameCount, started);
        int missed = 0;
        while (Warming.Count != 0 && missed < Warming.Count && Now() - started < ParticleWarmupBudget.Milliseconds)
        {
            if (_cursor >= Warming.Count) _cursor = 0;
            Entry entry = Warming[_cursor++];
            GeneralParticles owner = entry.Owner;
            if (owner == null) { Entries.Remove(owner!); RemoveWarmup(entry); continue; }
            if (entry.Failed || !Populating(owner)) { RemoveWarmup(entry); continue; }
            bool disabled = PlayerManager.Instance != null && (!PlayerManager.Instance.instellingen.Settings.particles ||
                (owner.particleType == GeneralParticles.ParticleType.OnlineGhost &&
                 PlayerManager.Instance.instellingen.Settings.disable_otherplayer_particles));
            if (!owner.isActiveAndEnabled || disabled ||
                !Budget.TryTake(owner.GetInstanceID(), Now())) { missed++; continue; }
            missed = 0;
            entry.LastWarmFrame = Time.frameCount;
            try
            {
                int index = Current(owner);
                if (index >= owner.poolSize) { Populating(owner) = false; RemoveWarmup(entry); continue; }
                GameObject root = Root(owner);
                ParticleBase particle = UnityEngine.Object.Instantiate(
                    owner.particlePrefabs[UnityEngine.Random.Range(0, owner.particlePrefabs.Count)], root.transform);
                owner.particlesPool.Add(particle);
                particle.gameObject.name = "Particle" + index;
                particle.poolIndex = index;
                particle.particleSpawner = owner;
                particle.DisableParticle();
                Current(owner) = index + 1;
                if (index + 1 >= owner.poolSize) { Populating(owner) = false; RemoveWarmup(entry); }
            }
            catch (Exception exception)
            {
                entry.Failed = true;
                RemoveWarmup(entry);
                RestoreQueue(owner);
                PerformanceRuntime.Logger.LogWarning($"Particle warmup restored vanilla processing: {exception.GetBaseException().Message}");
            }
        }
    }

    public static void OnOptionsChanged()
    {
        if (Enabled)
        {
            foreach (Entry entry in Entries.Values)
                if (entry.Owner != null) RefreshWarmup(entry, Populating(entry.Owner));
            return;
        }
        foreach (Entry entry in Entries.Values) { RestoreQueue(entry.Owner); entry.Warming = false; }
        Warming.Clear(); _cursor = 0;
    }

    public static void Shutdown()
    {
        foreach (Entry entry in Entries.Values) RestoreQueue(entry.Owner);
        Entries.Clear(); Warming.Clear(); _cursor = 0; _validated = false;
    }

    public static IEnumerable<CodeInstruction> QueueTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        int expectedFields = __originalMethod.Name == "SpawnParticle" ? 4 : 1;
        if (code.Count(value => value.LoadsField(FreeField)) != expectedFields)
            throw new InvalidOperationException($"GeneralParticles.{__originalMethod.Name}: free-list field anchors changed.");
        var replacements = new Dictionary<MethodInfo, string>
        {
            { AccessTools.PropertyGetter(typeof(List<int>), "Count"), nameof(Count) },
            { AccessTools.PropertyGetter(typeof(List<int>), "Item"), nameof(Peek) },
            { AccessTools.Method(typeof(List<int>), "Add"), nameof(Add) },
            { AccessTools.Method(typeof(List<int>), "RemoveAt"), nameof(RemoveAt) },
            { AccessTools.Method(typeof(List<int>), "Clear"), nameof(Clear) },
        };
        int replaced = 0;
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.LoadsField(FreeField))
                yield return new CodeInstruction(OpCodes.Nop).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
            else if (instruction.operand is MethodInfo method && replacements.TryGetValue(method, out var name))
            {
                replaced++;
                yield return CodeInstruction.Call(typeof(ParticlePoolRuntime), name).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
            }
            else yield return instruction;
        }
        if (replaced != expectedFields)
            throw new InvalidOperationException($"GeneralParticles.{__originalMethod.Name}: unexpected free-list operations.");
    }
}
