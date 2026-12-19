using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ZeepCentraal.Optikist;

internal sealed class PatchSpec
{
    public PatchSpec(Type target, string name, Type patches, string? prefix = null,
        string? postfix = null, string? transpiler = null, string? finalizer = null, Type[]? arguments = null, Type[]? fieldTypes = null, Action? preflight = null)
    { Target = target; Name = name; Patches = patches; Prefix = prefix; Postfix = postfix;
      Transpiler = transpiler; Finalizer = finalizer; Arguments = arguments; FieldTypes = fieldTypes; Preflight = preflight; }
    public Type Target { get; }
    public string Name { get; }
    public Type Patches { get; }
    public string? Prefix { get; }
    public string? Postfix { get; }
    public string? Transpiler { get; }
    public string? Finalizer { get; }
    public Type[]? Arguments { get; }
    public Type[]? FieldTypes { get; }
    public Action? Preflight { get; }
}

internal static class PatchModuleInstaller
{
    public static bool Install(Harmony harmony, Action<string> warn, Feature module, params PatchSpec[] specs)
        => FeatureAvailability.Validate(module, () => Apply(harmony, specs), warn);

    private static void Apply(Harmony harmony, PatchSpec[] specs)
    {
        HarmonyMethod? Wrap(MethodInfo? method) => method == null ? null : new HarmonyMethod(method);
        ApplyGroup(specs,
            (target, prefix, postfix, transpiler, finalizer) =>
                harmony.Patch(target, Wrap(prefix), Wrap(postfix), Wrap(transpiler), Wrap(finalizer), null),
            (target, patch) => harmony.Unpatch(target, patch));
    }

    internal static void ApplyGroup(PatchSpec[] specs,
        Action<MethodInfo, MethodInfo?, MethodInfo?, MethodInfo?, MethodInfo?> apply,
        Action<MethodInfo, MethodInfo> remove)
    {
        var installed = new List<(MethodInfo Target, MethodInfo Patch)>();
        var prepared = new List<(MethodInfo Target, MethodInfo? Prefix, MethodInfo? Postfix, MethodInfo? Transpiler, MethodInfo? Finalizer)>();
        try
        {
            foreach (PatchSpec spec in specs)
            {
                MethodInfo target = PatchContractRuntime.Method(spec.Target, spec.Name, spec.Arguments)
                    ?? throw new InvalidOperationException(PatchContractRuntime.LastError);
                if (!PatchContractRuntime.ValidateFields(spec.Target))
                    throw new InvalidOperationException(PatchContractRuntime.LastError);
                MethodInfo? Resolve(string? name) => name == null ? null :
                    AccessTools.Method(spec.Patches, name) ?? throw new MissingMethodException(spec.Patches.FullName, name);
                MethodInfo? prefix = Resolve(spec.Prefix), postfix = Resolve(spec.Postfix);
                MethodInfo? transpiler = Resolve(spec.Transpiler), finalizer = Resolve(spec.Finalizer);
                if (spec.FieldTypes != null && !PatchContractRuntime.ValidateFields(spec.FieldTypes))
                    throw new InvalidOperationException(PatchContractRuntime.LastError);
                PatchContractRuntime.ValidateInjection(target, prefix, postfix, finalizer);
                spec.Preflight?.Invoke();
                prepared.Add((target, prefix, postfix, transpiler, finalizer));
            }

            // Validate the complete group before touching any game method.
            foreach (var (target, prefix, postfix, transpiler, finalizer) in prepared)
            {
                foreach (MethodInfo? patch in new[] { prefix, postfix, transpiler, finalizer })
                    if (patch != null) installed.Add((target, patch));
                try { apply(target, prefix, postfix, transpiler, finalizer); }
                catch (Exception error)
                {
                    throw new InvalidOperationException($"{target.DeclaringType?.FullName}.{target}: {error.GetBaseException().Message}", error);
                }
            }
        }
        catch
        {
            for (int index = installed.Count - 1; index >= 0; index--)
                remove(installed[index].Target, installed[index].Patch);
            throw;
        }
    }
}
