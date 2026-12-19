using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ZeepCentraal.Optikist;

internal static class PatchContractRuntime
{
    public static string LastError { get; private set; } = string.Empty;

    public static string TypeName(Type type)
    {
        if (type.IsByRef) return TypeName(type.GetElementType()!) + "&";
        if (type.IsArray) return TypeName(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericType)
            return type.GetGenericTypeDefinition().FullName + "<" +
                   string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">";
        return type.FullName!;
    }

    public static MethodInfo? Method(Type type, string name, Type[]? arguments = null)
    {
        PatchMethodContract? contract = PatchContracts.Methods.SingleOrDefault(value =>
            value.TypeName == type.FullName && value.Name == name);
        if (contract != null)
        {
            MethodInfo? method = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static).SingleOrDefault(value => value.Name == name &&
                value.IsStatic == contract.IsStatic && TypeName(value.ReturnType) == contract.ReturnType &&
                value.GetParameters().Select(parameter => TypeName(parameter.ParameterType)).SequenceEqual(contract.Arguments));
            if (method != null && (arguments == null ||
                method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(arguments)))
                return method;
        }
        LastError = contract == null
            ? $"No V18 method contract: {type.FullName}.{name}"
            : $"V18 method contract mismatch: {type.FullName}.{name}; expected " +
              $"{(contract.IsStatic ? "static" : "instance")} {contract.ReturnType} ({string.Join(", ", contract.Arguments)}); " +
              "found " + string.Join(" or ", type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                  BindingFlags.Instance | BindingFlags.Static).Where(m => m.Name == name)
                  .Select(m => m.ToString()).DefaultIfEmpty("no matching method"));
        return null;
    }

    public static bool ValidateFields(params Type[] types)
    {
        foreach (Type type in types)
        {
            for (Type? owner = type; owner != null; owner = owner.BaseType)
            {
                foreach (PatchFieldContract contract in PatchContracts.Fields.Where(value => value.TypeName == owner.FullName))
                {
                    FieldInfo? field = AccessTools.Field(owner, contract.Name);
                    if (field == null || TypeName(field.FieldType) != contract.FieldType)
                    {
                        LastError = $"V18 field contract mismatch: {owner.FullName}.{contract.Name} " +
                            $"(expected {contract.FieldType}, found {(field == null ? "missing" : TypeName(field.FieldType))})";
                        return false;
                    }
                }
            }
        }
        return true;
    }

    public static void ValidateInjection(MethodInfo original, params MethodInfo?[] patches)
    {
        foreach (MethodInfo? patch in patches)
        {
            if (patch == null) continue;
            foreach (ParameterInfo parameter in patch.GetParameters())
            {
                string name = parameter.Name ?? string.Empty;
                Type actual = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
                Type? expected;
                if (name.StartsWith("___", StringComparison.Ordinal))
                    expected = AccessTools.Field(original.DeclaringType!, name.Substring(3))?.FieldType;
                else if (name == "__result") expected = original.ReturnType;
                else if (name == "__instance") expected = original.DeclaringType;
                else if (name.StartsWith("__", StringComparison.Ordinal)) continue;
                else expected = original.GetParameters().FirstOrDefault(value => value.Name == name)?.ParameterType;
                if (expected?.IsByRef == true) expected = expected.GetElementType();
                if (expected == null || actual != expected)
                    throw new InvalidOperationException($"Patch injection mismatch: {patch.Name}.{name} for {original.DeclaringType!.Name}.{original.Name}");
            }
        }
    }
}
