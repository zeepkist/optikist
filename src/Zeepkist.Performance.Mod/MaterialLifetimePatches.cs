using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist;

// Lives with the material's consumer, so cleanup still works after plugin unpatching.
internal sealed class MaterialLifetimeOwner : MonoBehaviour
{
    public readonly OwnedMaterialSlot<Material> Slot = new OwnedMaterialSlot<Material>();
    public ParticleBase? Particle;
    public CheckpointGlowController? Checkpoint;
    private static readonly FieldInfo Altered = AccessTools.Field(typeof(CheckpointGlowController), "alteredMaterial");
    private static readonly FieldInfo Base = AccessTools.Field(typeof(CheckpointGlowController), "baseMaterial");

    public Material Acquire(Material source)
    {
        Material? previousSource = Slot.Source;
        return Slot.Acquire(source, material => new Material(material),
            (owned, original) => { owned.shader = original.shader; owned.CopyPropertiesFromMaterial(original); },
            old => Retire(old, previousSource));
    }

    private void Retire(Material owned, Material? source)
    {
        if (Particle != null)
        {
            if (Particle.rend != null && Particle.rend.sharedMaterial == owned) Particle.rend.sharedMaterial = source;
            if (Particle.trail != null && Particle.trail.sharedMaterial == owned) Particle.trail.sharedMaterial = source;
            foreach (MeshRenderer renderer in Particle.rends)
                if (renderer != null && renderer.sharedMaterial == owned) renderer.sharedMaterial = source;
        }
        if (Checkpoint != null)
        {
            if (Checkpoint.rend != null && Checkpoint.rend.sharedMaterial == owned) Checkpoint.rend.sharedMaterial = source;
            if (Base.GetValue(Checkpoint) as Material == owned) Base.SetValue(Checkpoint, source);
            // During a replacement constructor the caller immediately assigns the new owned value.
            if (Altered.GetValue(Checkpoint) as Material == owned) Altered.SetValue(Checkpoint, source);
        }
        if (owned != null) Destroy(owned);
    }

    public void RestoreParticle()
    {
        Material? source = Slot.Source;
        Slot.Release(owned => Retire(owned, source));
    }

    private void LateUpdate()
    {
        if (Particle == null && Checkpoint == null) { RestoreParticle(); Destroy(this); return; }
        // Disabled/unloaded checkpoints keep their currently used clone until vanilla replaces it.
        // This lifetime component retains ownership, rather than abandoning the native material.
        if (Checkpoint != null && Slot.Owned != null &&
            (Checkpoint.rend == null || Checkpoint.rend.sharedMaterial != Slot.Owned) &&
            Base.GetValue(Checkpoint) as Material != Slot.Owned &&
            Altered.GetValue(Checkpoint) as Material != Slot.Owned)
            RestoreParticle();
    }

    private void OnDestroy() => RestoreParticle();
}

internal static class MaterialLifetimePatches
{
    private static readonly List<MaterialLifetimeOwner> Owners = new List<MaterialLifetimeOwner>();
    private static bool Enabled => PerformanceRuntime.Active && PerformanceRuntime.Options.EnableMaterialLifetime;

    private static readonly ConditionalWeakTable<Component, MaterialLifetimeOwner> ByConsumer =
        new ConditionalWeakTable<Component, MaterialLifetimeOwner>();
    private static MaterialLifetimeOwner Owner(Component component) => ByConsumer.GetValue(component, CreateOwner);

    private static MaterialLifetimeOwner CreateOwner(Component component)
    {
        foreach (MaterialLifetimeOwner existing in component.GetComponents<MaterialLifetimeOwner>())
            if (existing.Particle == component || existing.Checkpoint == component) return existing;
        var owner = component.gameObject.AddComponent<MaterialLifetimeOwner>();
        owner.Particle = component as ParticleBase;
        owner.Checkpoint = component as CheckpointGlowController;
        owner.enabled = owner.Checkpoint != null;
        Owners.Add(owner);
        return owner;
    }

    public static Material ParticleMaterial(Renderer renderer, ParticleBase particle)
    {
        if (!Enabled) return renderer.material;
        Material material = Owner(particle).Acquire(renderer.sharedMaterial);
        renderer.sharedMaterial = material;
        return material;
    }

    public static void ParticleDestroyPrefix(ParticleBase __instance)
    {
        if (ByConsumer.TryGetValue(__instance, out MaterialLifetimeOwner owner) && owner != null)
            owner.RestoreParticle();
    }

    public static Material CheckpointMaterial(Material source, CheckpointGlowController checkpoint)
        => Enabled ? Owner(checkpoint).Acquire(source) : new Material(source);

    public static void OnOptionsChanged()
    {
        for (int index = Owners.Count - 1; index >= 0; index--)
        {
            MaterialLifetimeOwner owner = Owners[index];
            if (owner == null) { Owners.RemoveAt(index); continue; }
            if (!Enabled && owner.Particle != null) owner.RestoreParticle();
        }
    }

    public static void Shutdown()
    {
        foreach (MaterialLifetimeOwner owner in Owners)
            if (owner != null && owner.Particle != null) owner.RestoreParticle();
        Owners.Clear();
    }

    public static IEnumerable<CodeInstruction> ParticleTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo getter = AccessTools.PropertyGetter(typeof(Renderer), "material");
        if (code.Count(value => value.Calls(getter)) != 3)
            throw new InvalidOperationException("ParticleBase.DoTrail: expected three material getters.");
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.Calls(getter))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return CodeInstruction.Call(typeof(MaterialLifetimePatches), nameof(ParticleMaterial));
            }
            else yield return instruction;
        }
    }

    public static IEnumerable<CodeInstruction> CheckpointTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        var constructor = typeof(Material).GetConstructor(new[] { typeof(Material) });
        int expected = __originalMethod.Name == "Start" ? 2 : 1;
        if (code.Count(value => value.opcode == OpCodes.Newobj && Equals(value.operand, constructor)) != expected)
            throw new InvalidOperationException($"CheckpointGlowController.{__originalMethod.Name}: expected {expected} material constructors.");
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return CodeInstruction.Call(typeof(MaterialLifetimePatches), nameof(CheckpointMaterial));
            }
            else yield return instruction;
        }
    }
}
