using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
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
    public static bool Install(Harmony harmony, ManualLogSource logger, string module, params PatchSpec[] specs)
    {
        var installed = new List<(MethodInfo Target, MethodInfo Patch)>();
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
                foreach (MethodInfo? patch in new[] { prefix, postfix, transpiler, finalizer })
                    if (patch != null) installed.Add((target, patch));
                HarmonyMethod? Wrap(MethodInfo? method) => method == null ? null : new HarmonyMethod(method);
                harmony.Patch(target, Wrap(prefix), Wrap(postfix), Wrap(transpiler), Wrap(finalizer), null);
            }
            return true;
        }
        catch (Exception exception)
        {
            for (int index = installed.Count - 1; index >= 0; index--)
                harmony.Unpatch(installed[index].Target, installed[index].Patch);
            logger.LogWarning($"Performance module '{module}' disabled: {exception.GetBaseException().Message}");
            return false;
        }
    }
}
