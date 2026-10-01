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
        public bool Managed, Failed;
        public int LastWarmFrame = -1;
    }
    private static readonly Dictionary<GeneralParticles, Entry> Entries = new Dictionary<GeneralParticles, Entry>();
    private static readonly List<Entry> Ordered = new List<Entry>();
    private static readonly FieldInfo FreeField = AccessTools.Field(typeof(GeneralParticles), "freeParticles");
    private static readonly FieldInfo Populating = AccessTools.Field(typeof(GeneralParticles), "isPopulatingPool");
    private static readonly FieldInfo Current = AccessTools.Field(typeof(GeneralParticles), "populatingPoolCurrentI");
    private static readonly FieldInfo Root = AccessTools.Field(typeof(GeneralParticles), "particleGameObject");
    private static readonly ParticleWarmupBudget Budget = new ParticleWarmupBudget();
    private static int _cursor;
    private static bool _validated;
    private static bool Enabled => _validated && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableParticlePoolOptimization;
    public static void Configure(bool validated) => _validated = validated;

    private static Entry Get(GeneralParticles owner)
    {
        if (!Entries.TryGetValue(owner, out Entry entry))
        {
            entry = new Entry { Owner = owner, Native = (List<int>)FreeField.GetValue(owner) };
            Entries.Add(owner, entry);
            Ordered.Add(entry);
        }
        if (!entry.Managed) { entry.Free.Capture(entry.Native); entry.Managed = true; }
        return entry;
    }

    public static int Count(GeneralParticles owner) => Enabled ? Get(owner).Free.Count : ((List<int>)FreeField.GetValue(owner)).Count;
    public static int Peek(GeneralParticles owner, int index) => Enabled ? Get(owner).Free.Peek(index) : ((List<int>)FreeField.GetValue(owner))[index];
    public static void Add(GeneralParticles owner, int index)
    {
        if (Enabled) Get(owner).Free.Add(index); else ((List<int>)FreeField.GetValue(owner)).Add(index);
    }
    public static void RemoveAt(GeneralParticles owner, int index)
    {
        if (Enabled) Get(owner).Free.RemoveAt(index); else ((List<int>)FreeField.GetValue(owner)).RemoveAt(index);
    }
    public static void Clear(GeneralParticles owner)
    {
        if (Entries.TryGetValue(owner, out Entry entry)) entry.Free.Clear();
        ((List<int>)FreeField.GetValue(owner)).Clear();
    }

    public static void RestoreQueue(GeneralParticles owner)
    {
        if (Entries.TryGetValue(owner, out Entry entry) && entry.Managed)
        { entry.Free.Restore(entry.Native); entry.Managed = false; }
    }

    public static void AwakePostfix(GeneralParticles __instance)
    {
        if (Enabled) Get(__instance).Failed = false;
    }

    public static void DestroyPrefix(GeneralParticles __instance)
    {
        RestoreQueue(__instance);
        if (Entries.TryGetValue(__instance, out Entry entry)) Ordered.Remove(entry);
        Entries.Remove(__instance);
    }

    public static bool BeforeUpdate(GeneralParticles owner)
    {
        if (!Enabled) return true;
        Entry entry = Get(owner);
        return entry.Failed || (!(bool)Populating.GetValue(owner) && entry.LastWarmFrame != Time.frameCount);
    }

    public static void Tick()
    {
        if (!Enabled) return;
        double Now() => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;
        double started = Now();
        Budget.Begin(Time.frameCount, started);
        int missed = 0;
        while (Ordered.Count != 0 && missed < Ordered.Count && Now() - started < ParticleWarmupBudget.Milliseconds)
        {
            if (_cursor >= Ordered.Count) _cursor = 0;
            Entry entry = Ordered[_cursor++];
            GeneralParticles owner = entry.Owner;
            if (owner == null) { Entries.Remove(owner!); Ordered.Remove(entry); _cursor--; continue; }
            bool disabled = PlayerManager.Instance != null && (!PlayerManager.Instance.instellingen.Settings.particles ||
                (owner.particleType == GeneralParticles.ParticleType.OnlineGhost &&
                 PlayerManager.Instance.instellingen.Settings.disable_otherplayer_particles));
            if (entry.Failed || !owner.isActiveAndEnabled || disabled || !(bool)Populating.GetValue(owner) ||
                !Budget.TryTake(owner.GetInstanceID(), Now())) { missed++; continue; }
            missed = 0;
            entry.LastWarmFrame = Time.frameCount;
            try
            {
                int index = (int)Current.GetValue(owner);
                if (index >= owner.poolSize) { Populating.SetValue(owner, false); continue; }
                var root = (GameObject)Root.GetValue(owner);
                ParticleBase particle = UnityEngine.Object.Instantiate(
                    owner.particlePrefabs[UnityEngine.Random.Range(0, owner.particlePrefabs.Count)], root.transform);
                owner.particlesPool.Add(particle);
                particle.gameObject.name = "Particle" + index;
                particle.poolIndex = index;
                particle.particleSpawner = owner;
                particle.DisableParticle();
                Current.SetValue(owner, index + 1);
                if (index + 1 >= owner.poolSize) Populating.SetValue(owner, false);
            }
            catch (Exception exception)
            {
                entry.Failed = true;
                RestoreQueue(owner);
                PerformanceRuntime.Logger.LogWarning($"Particle warmup restored vanilla processing: {exception.GetBaseException().Message}");
            }
        }
    }

    public static void OnOptionsChanged()
    {
        if (Enabled) return;
        foreach (Entry entry in Ordered) RestoreQueue(entry.Owner);
    }

    public static void Shutdown()
    {
        foreach (Entry entry in Ordered) RestoreQueue(entry.Owner);
        Entries.Clear(); Ordered.Clear(); _cursor = 0; _validated = false;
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
            else if (instruction.operand is MethodInfo method && replacements.TryGetValue(method, out string name))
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
