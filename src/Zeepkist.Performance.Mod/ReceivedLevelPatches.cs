using System;
using System.Collections.Generic;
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
        => ReceivedLevelAssemblyPattern.Rewrite(instructions,
            AccessTools.Method(typeof(GeneralLevelLoadStatic), nameof(GeneralLevelLoadStatic.IsThisLevelDataStringV15)),
            AccessTools.Method(typeof(ReceivedLevelPatches), nameof(Assemble)));
}
