using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class FanPatches
{
    private static readonly ConditionalWeakTable<Fan, ReusableScratch<Collider>> Scratch =
        new ConditionalWeakTable<Fan, ReusableScratch<Collider>>();

    public static List<Collider> Rent(Fan fan)
        => PerformanceRuntime.Active && PerformanceRuntime.Options.EnableFanScratch
            ? Scratch.GetOrCreateValue(fan).Rent() : new List<Collider>();

    public static void Prefix(out bool __state)
        => __state = PerformanceRuntime.Active && PerformanceRuntime.Options.EnableFanScratch;

    public static Exception? Finalizer(Fan __instance, bool __state, Exception? __exception)
    {
        if (__state && Scratch.TryGetValue(__instance, out ReusableScratch<Collider> scratch)) scratch.Return();
        return __exception;
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var constructor = typeof(List<Collider>).GetConstructor(Type.EmptyTypes);
        if (code.Count(instruction => instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor)) != 1)
            throw new InvalidOperationException("Fan.FixedUpdate: expected one collider removal-list constructor.");
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return CodeInstruction.Call(typeof(FanPatches), nameof(Rent));
            }
            else yield return instruction;
        }
    }
}
