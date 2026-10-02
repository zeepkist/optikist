using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReceivedLevelAssemblyPatternTests
{
    public static bool Format(string text) => text.Length != 0;
    public static string Assemble(string[] lines) => ReceivedLevelText.Join(lines, Environment.NewLine);
    private static MethodInfo Method(string name) => typeof(ReceivedLevelAssemblyPatternTests).GetMethod(name)!;

    private static List<CodeInstruction> Loop(bool shortBranches)
    {
        ILGenerator generator = new DynamicMethod("labels", typeof(void), Type.EmptyTypes).GetILGenerator();
        Label condition = generator.DefineLabel(), body = generator.DefineLabel();
        var code = new List<CodeInstruction> {
            new(OpCodes.Ldstr, string.Empty), new(OpCodes.Stloc_0), new(OpCodes.Ldc_I4_0), new(OpCodes.Stloc_2),
            new(shortBranches ? OpCodes.Br_S : OpCodes.Br, condition), new(OpCodes.Ldloc_0),
            new(OpCodes.Ldarg_2), new(OpCodes.Ldloc_2), new(OpCodes.Ldelem_Ref),
            new(OpCodes.Call, typeof(Environment).GetProperty(nameof(Environment.NewLine))!.GetMethod),
            new(OpCodes.Call, typeof(string).GetMethod(nameof(string.Concat), new[] { typeof(string), typeof(string), typeof(string) })),
            new(OpCodes.Stloc_0), new(OpCodes.Ldloc_2), new(OpCodes.Ldc_I4_1), new(OpCodes.Add), new(OpCodes.Stloc_2),
            new(OpCodes.Ldloc_2), new(OpCodes.Ldarg_2), new(OpCodes.Ldlen), new(OpCodes.Conv_I4),
            new(shortBranches ? OpCodes.Blt_S : OpCodes.Blt, body), new(OpCodes.Ldloc_0),
            new(OpCodes.Call, Method(nameof(Format))), new(OpCodes.Pop), new(OpCodes.Ret)
        };
        code[5].labels.Add(body); code[16].labels.Add(condition);
        return code;
    }

    private static CodeInstruction[] Rewrite(List<CodeInstruction> code)
        => ReceivedLevelAssemblyPattern.Rewrite(code, Method(nameof(Format)), Method(nameof(Assemble))).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacesShortAndHarmonyNormalizedBranchesAndPreservesTail(bool shortBranches)
    {
        var code = Loop(shortBranches);
        ILGenerator generator = new DynamicMethod("entry", typeof(void), Type.EmptyTypes).GetILGenerator();
        Label entry = generator.DefineLabel();
        code[0].labels.Add(entry);
        var tail = code.Skip(21).ToArray();
        var rewritten = Rewrite(code);
        Assert.Equal(OpCodes.Ldarg_2, rewritten[0].opcode);
        Assert.Equal(new[] { entry }, rewritten[0].labels);
        Assert.True(rewritten[1].Calls(Method(nameof(Assemble))));
        Assert.Equal(OpCodes.Stloc_0, rewritten[2].opcode);
        Assert.Equal(tail, rewritten.Skip(3));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(20)]
    public void RejectsChangedInternalBranchTargets(int index)
    {
        var code = Loop(false);
        code[index].operand = code[index == 4 ? 20 : 4].operand;
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsOutsideBranchOrSwitchIntoRemovedLoop(bool switchBranch)
    {
        var code = Loop(false);
        Label body = code[5].labels[0];
        code.Add(switchBranch ? new CodeInstruction(OpCodes.Switch, new[] { body }) : new CodeInstruction(OpCodes.Br, body));
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
    }

    [Fact]
    public void RejectsExceptionsAndUnexpectedInstructionsOrMethods()
    {
        var code = Loop(false);
        code[0].blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
        code = Loop(false); code[20].opcode = OpCodes.Ble;
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
        code = Loop(false); code[10].operand = Method(nameof(Assemble));
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
        code = Loop(false); code[22].operand = typeof(string).GetMethod(nameof(string.IsNullOrEmpty));
        Assert.Throws<InvalidOperationException>(() => Rewrite(code));
    }
}
