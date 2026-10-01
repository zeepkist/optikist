using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace ZeepCentraal.Optikist;

internal static class ReceivedLevelPatches
{
    public static string Assemble(string[] lines)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableReceivedLevelBuilder)
            return ReceivedLevelText.Join(lines, Environment.NewLine);
        string result = string.Empty;
        for (int index = 0; index < lines.Length; index++) result = result + lines[index] + Environment.NewLine;
        return result;
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        OpCode[] expected = { OpCodes.Ldstr, OpCodes.Stloc_0, OpCodes.Ldc_I4_0, OpCodes.Stloc_2,
            OpCodes.Br_S, OpCodes.Ldloc_0, OpCodes.Ldarg_2, OpCodes.Ldloc_2, OpCodes.Ldelem_Ref,
            OpCodes.Call, OpCodes.Call, OpCodes.Stloc_0, OpCodes.Ldloc_2, OpCodes.Ldc_I4_1,
            OpCodes.Add, OpCodes.Stloc_2, OpCodes.Ldloc_2, OpCodes.Ldarg_2, OpCodes.Ldlen,
            OpCodes.Conv_I4, OpCodes.Blt_S, OpCodes.Ldloc_0, OpCodes.Call };
        if (code.Count < expected.Length || !code.Take(expected.Length).Select(value => value.opcode).SequenceEqual(expected) ||
            !Equals(code[0].operand, string.Empty) ||
            !code[9].Calls(AccessTools.PropertyGetter(typeof(Environment), nameof(Environment.NewLine))) ||
            !code[10].Calls(AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string), typeof(string), typeof(string) })) ||
            !code[22].Calls(AccessTools.Method(typeof(GeneralLevelLoadStatic), nameof(GeneralLevelLoadStatic.IsThisLevelDataStringV15))) ||
            code.Take(21).Any(value => value.blocks.Count != 0))
            throw new InvalidOperationException("SetupGame.OnLevelDataReceived: V18 packet assembly loop changed.");
        var removedLabels = new HashSet<Label>(code.Take(21).SelectMany(value => value.labels));
        if (code.Skip(21).Any(value => value.operand is Label label && removedLabels.Contains(label)))
            throw new InvalidOperationException("SetupGame.OnLevelDataReceived: unexpected branch into packet assembly.");
        yield return new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(code[0]);
        yield return CodeInstruction.Call(typeof(ReceivedLevelPatches), nameof(Assemble));
        yield return new CodeInstruction(OpCodes.Stloc_0);
        foreach (CodeInstruction instruction in code.Skip(21)) yield return instruction;
    }
}
