using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ZeepCentraal.Optikist;

internal static class ReceivedLevelAssemblyPattern
{
    private static readonly OpCode[] Expected = { OpCodes.Ldstr, OpCodes.Stloc_0, OpCodes.Ldc_I4_0, OpCodes.Stloc_2,
        OpCodes.Br, OpCodes.Ldloc_0, OpCodes.Ldarg_2, OpCodes.Ldloc_2, OpCodes.Ldelem_Ref,
        OpCodes.Call, OpCodes.Call, OpCodes.Stloc_0, OpCodes.Ldloc_2, OpCodes.Ldc_I4_1,
        OpCodes.Add, OpCodes.Stloc_2, OpCodes.Ldloc_2, OpCodes.Ldarg_2, OpCodes.Ldlen,
        OpCodes.Conv_I4, OpCodes.Blt, OpCodes.Ldloc_0, OpCodes.Call };

    public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
        MethodInfo formatCheck, MethodInfo assemble)
    {
        var code = instructions.ToList();
        if (code.Count < Expected.Length ||
            !code.Take(Expected.Length).Select(value => NormalizeBranch(value.opcode)).SequenceEqual(Expected) ||
            !Equals(code[0].operand, string.Empty) ||
            !code[9].Calls(AccessTools.PropertyGetter(typeof(Environment), nameof(Environment.NewLine))) ||
            !code[10].Calls(AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string), typeof(string), typeof(string) })) ||
            !code[22].Calls(formatCheck) || code.Take(21).Any(value => value.blocks.Count != 0) ||
            !(code[4].operand is Label condition) || !code[16].labels.Contains(condition) ||
            !(code[20].operand is Label body) || !code[5].labels.Contains(body))
            throw new InvalidOperationException("SetupGame.OnLevelDataReceived: V18 packet assembly loop changed.");

        var removedLabels = new HashSet<Label>(code.Take(21).SelectMany(value => value.labels));
        if (code.Skip(21).Any(value =>
                value.operand is Label label && removedLabels.Contains(label) ||
                value.operand is Label[] labels && labels.Any(removedLabels.Contains)))
            throw new InvalidOperationException("SetupGame.OnLevelDataReceived: unexpected branch into packet assembly.");

        yield return new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(code[0]);
        yield return new CodeInstruction(OpCodes.Call, assemble);
        yield return new CodeInstruction(OpCodes.Stloc_0);
        foreach (CodeInstruction instruction in code.Skip(21)) yield return instruction;
    }

    private static OpCode NormalizeBranch(OpCode opcode)
        => opcode == OpCodes.Br_S ? OpCodes.Br : opcode == OpCodes.Blt_S ? OpCodes.Blt : opcode;
}
