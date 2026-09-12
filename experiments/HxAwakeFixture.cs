using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// Harness only. Do not run real Hx lighting initialization against synthetic
// assets. Only this exact disabled fixture component skips Awake; the real shipped
// image-effect callback and its method body remain present for handoff tests.
public sealed class HxAwakeFixture : IDisposable
{
    private const string Id = "optikist.gatea.hx-awake-fixture";
    private static Component _fixture;
    private readonly Harmony _harmony = new Harmony(Id);
    private readonly MethodInfo _awake;
    public HxAwakeFixture(Component fixture)
    {
        if (_fixture != null) throw new InvalidOperationException("Hx fixture already active.");
        _fixture = fixture;
        _awake = fixture.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        _harmony.Patch(_awake, prefix: new HarmonyMethod(typeof(HxAwakeFixture), nameof(Before)));
    }
    private static bool Before(object __instance) => !ReferenceEquals(__instance, _fixture);
    public void Dispose() { _harmony.Unpatch(_awake, HarmonyPatchType.All, Id); _fixture = null; }
}
