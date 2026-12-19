using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[Collection("Runtime patches")]
public sealed class PatchContractRuntimeTests
{
    private static bool Prefix() => true;

    [Fact]
    public void IncompatibleGroupPreservesOptionsAndRechecksOnNextEnable()
    {
        var options = new PerformanceOptions();
        var warnings = new List<string>();
        var missing = new PatchSpec(FakeType("BlockEdit_CustomLight"), "UpdateLight", GetType(), prefix: nameof(Prefix));
        try
        {
            for (int i = 0; i < 2; i++)
                Assert.False(PatchModuleInstaller.Install(null!, warnings.Add, Feature.LightUpdates, missing));
            Assert.Contains("BlockEdit_CustomLight.UpdateLight", Assert.Single(warnings));
            Assert.True(options.EnableCustomLightBudget);
            Assert.False(FeatureAvailability.Available(Feature.LightLimits));
            Assert.True(FeatureAvailability.Available(Feature.Lamps));
            FeatureAvailability.Reset();
            Assert.True(FeatureAvailability.Available(Feature.LightLimits));
        }
        finally { FeatureAvailability.Reset(); }
    }

    [Fact]
    public void PreflightFailurePreventsAnyWritesAndAllowsRetryAfterReset()
    {
        var target = FakeType("Fan", methodName: "FixedUpdate");
        var first = new PatchSpec(target, "FixedUpdate", GetType(), prefix: nameof(Prefix));
        var second = new PatchSpec(target, "FixedUpdate", GetType(), prefix: nameof(Prefix),
            preflight: () => throw new MissingFieldException("fan field"));
        int writes = 0;
        void Attempt(PatchSpec[] group) => PatchModuleInstaller.ApplyGroup(group,
            (_, _, _, _, _) => writes++, (_, _) => writes++);
        try
        {
            Assert.False(FeatureAvailability.Validate(Feature.Fan, () => Attempt(new[] { first, second }), _ => { }));
            Assert.Equal(0, writes);
            FeatureAvailability.Reset();
            Assert.True(FeatureAvailability.Validate(Feature.Fan, () => Attempt(new[] { first }), _ => { }));
            Assert.Equal(1, writes);
        }
        finally { FeatureAvailability.Reset(); }
    }

    [Fact]
    public void FailedSecondHookRollsBackOnlyItsGroupInReverseOrder()
    {
        var a = FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", arguments: new[] { typeof(bool) });
        var b = FakeType("Fan", methodName: "FixedUpdate");
        var specs = new[] { new PatchSpec(a, "UpdateLight", GetType(), prefix: nameof(Prefix)),
            new PatchSpec(b, "FixedUpdate", GetType(), prefix: nameof(Prefix)) };
        var removed = new List<string>();
        Assert.Throws<InvalidOperationException>(() => PatchModuleInstaller.ApplyGroup(specs,
            (target, _, _, _, _) => { if (target.DeclaringType == b) throw new InvalidOperationException(); },
            (target, _) => removed.Add(target.Name)));
        Assert.Equal(new[] { "FixedUpdate", "UpdateLight" }, removed);
    }

    [Theory]
    [InlineData("Particles", "ParticlePool")]
    [InlineData("ParticlePool", "Particles")]
    [InlineData("WheelJobs", "Wheels")]
    [InlineData("NumericalJobs", "MeshLod")]
    public void ScalarFallbackStaysAvailable(string failure, string retained)
    {
        var failed = Enum.Parse<Feature>(failure);
        var fallback = Enum.Parse<Feature>(retained);
        try
        {
            FeatureAvailability.Validate(failed, () => throw new MissingMethodException(), _ => { });
            Assert.False(FeatureAvailability.Available(failed));
            Assert.True(FeatureAvailability.Available(fallback));
        }
        finally { FeatureAvailability.Reset(); }
    }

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
        Assert.NotNull(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", arguments: new[] { typeof(bool) }), "UpdateLight"));
        Assert.Null(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", arguments: new[] { typeof(int) }), "UpdateLight"));
    }

    [Fact]
    public void AcceptsCompleteContractAndRejectsChangedArgumentsReturnAndStaticness()
    {
        Type valid = FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", returnType: typeof(void), arguments: new[] { typeof(bool) });
        // Method is inspected only; no generated or game method is executed.
        Assert.NotNull(PatchContractRuntime.Method(valid, "UpdateLight", new[] { typeof(bool) }));
        Assert.Null(PatchContractRuntime.Method(valid, "UpdateLight", new[] { typeof(int) }));
        Assert.Null(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", returnType: typeof(int),
            arguments: new[] { typeof(bool) }), "UpdateLight"));
        Assert.Null(PatchContractRuntime.Method(FakeType("BlockEdit_CustomLight", methodName: "UpdateLight", returnType: typeof(void),
            arguments: new[] { typeof(bool) }, isStatic: true), "UpdateLight"));
        Assert.Contains("BlockEdit_CustomLight.UpdateLight", PatchContractRuntime.LastError);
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
