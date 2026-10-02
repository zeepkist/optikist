using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PatchContractRuntimeTests
{
    private static Type FakeType(string name, string? fieldName = null, Type? fieldType = null,
        string methodName = "Update", Type? returnType = null, Type[]? arguments = null, bool isStatic = false)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ContractTest" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        TypeBuilder type = assembly.DefineDynamicModule("Tests").DefineType(name, TypeAttributes.Public);
        if (fieldName != null) type.DefineField(fieldName, fieldType!, FieldAttributes.Private);
        MethodBuilder method = type.DefineMethod(methodName, MethodAttributes.Public | (isStatic ? MethodAttributes.Static : 0),
            returnType ?? typeof(void), arguments ?? Type.EmptyTypes);
        ILGenerator il = method.GetILGenerator();
        if (returnType != null && !returnType.IsValueType && returnType != typeof(void)) il.Emit(OpCodes.Ldnull);
        if (returnType == typeof(int)) il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        return type.CreateType()!;
    }

    [Fact]
    public void UnregisteredTargetsNeverInstallSilently()
    {
        Assert.Null(PatchContractRuntime.Method(FakeType("UnregisteredReflectionTarget"), "Update"));
        Assert.Null(PatchContractRuntime.Method(FakeType("UnityEngine.Rendering.PostProcessing.PostProcessLayer", methodName: "UpdateVolumeSystem", arguments: new[] { typeof(UnityEngine.Camera) }), "UpdateVolumeSystem"));
        Assert.NotNull(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", arguments: new[] { typeof(bool) }), "UpdateLight"));
        Assert.Null(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", arguments: new[] { typeof(int) }), "UpdateLight"));
    }

    [Fact]
    public void AcceptsCompleteContractAndRejectsChangedArgumentsReturnAndStaticness()
    {
        Type valid = FakeType("Extensions", methodName: "FastCSVSplit", returnType: typeof(string[]), arguments: new[] { typeof(string) }, isStatic: true);
        // Method is inspected only; no generated or game method is executed.
        Assert.NotNull(PatchContractRuntime.Method(valid, "FastCSVSplit", new[] { typeof(string) }));
        Assert.Null(PatchContractRuntime.Method(valid, "FastCSVSplit", new[] { typeof(int) }));
        Assert.Null(PatchContractRuntime.Method(FakeType("Extensions", methodName: "FastCSVSplit", returnType: typeof(int),
            arguments: new[] { typeof(string) }, isStatic: true), "FastCSVSplit"));
        Assert.Null(PatchContractRuntime.Method(FakeType("Extensions", methodName: "FastCSVSplit", returnType: typeof(string[]),
            arguments: new[] { typeof(string) }), "FastCSVSplit"));
        Assert.Contains("Extensions.FastCSVSplit", PatchContractRuntime.LastError);
    }

    [Fact]
    public void MissingOrRetypedPrivateFieldsRejectTheModule()
    {
        Assert.True(PatchContractRuntime.ValidateFields(FakeType("LogicScript_Base", "newInputState", typeof(List<long>))));
        Assert.False(PatchContractRuntime.ValidateFields(FakeType("LogicScript_Base", "newInputState", typeof(List<int>))));
        Assert.Contains("LogicScript_Base.newInputState", PatchContractRuntime.LastError);
        Assert.False(PatchContractRuntime.ValidateFields(FakeType("LogicScript_Base")));
    }

    [Fact]
    public void FieldInjectionRejectsMismatchesBeforeHarmonyInstallsAPatch()
    {
        Type target = FakeType("LogicScript_Base", "newInputState", typeof(List<long>));
        MethodInfo original = target.GetMethod("Update")!;
        MethodInfo correct = typeof(PatchContractRuntimeTests).GetMethod(nameof(Correct), BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo wrong = typeof(PatchContractRuntimeTests).GetMethod(nameof(Wrong), BindingFlags.Static | BindingFlags.NonPublic)!;
        PatchContractRuntime.ValidateInjection(original, correct);
        Assert.Throws<InvalidOperationException>(() => PatchContractRuntime.ValidateInjection(original, wrong));
    }

    private static void Correct(List<long> ___newInputState) { }
    private static void Wrong(List<int> ___newInputState) { }
}
