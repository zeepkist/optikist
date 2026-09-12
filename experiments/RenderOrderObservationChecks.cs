using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ZeepCentraal.GateA.CameraDiagnostic;

internal static class RenderOrderObservationChecks
{
    public static void Validate(string shippedAssembly)
    {
        Assembly.LoadFrom(shippedAssembly);
        Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(shippedAssembly), "HxVolumetricLighting.dll"));
        const string owner = "zeepcentraal.gatea.cameraprobe.renderorder";
        var observer = new RenderOrderObservation(Debug.Log, camera => "Fixture");
        try
        {
            var patched = Harmony.GetAllPatchedMethods().Where(m => Harmony.GetPatchInfo(m).Owners.Contains(owner)).ToArray();
            Require(patched.Length == 5, "five real shipped methods patched");
            foreach (var method in patched)
            {
                var info = Harmony.GetPatchInfo(method);
                Require(info.Prefixes.Count(p => p.owner == owner) == 1 && info.Finalizers.Count(p => p.owner == owner) == 1,
                    "observational prefix/finalizer pair");
                Require(!info.Transpilers.Any(p => p.owner == owner), "no observer transpiler");
            }
            var failure = new InvalidOperationException("Original render failure fixture");
            var leave = typeof(RenderOrderObservation).GetMethod("Leave", BindingFlags.Static | BindingFlags.NonPublic);
            Require(ReferenceEquals(leave.Invoke(null, new object[] { null, patched[0], failure }), failure), "exception identity preserved");
            Require(leave.Invoke(null, new object[] { null, patched[0], null }) == null, "normal completion preserved");
            bool rejected = false;
            try { new RenderOrderObservation(Debug.Log, camera => "Fixture"); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "duplicate observer rejected");
        }
        finally { observer.Dispose(); observer.Dispose(); }
        Require(!Harmony.GetAllPatchedMethods().Any(m => Harmony.GetPatchInfo(m).Owners.Contains(owner)), "all observer patches removed");
        Debug.Log("Gate A render-order observation checks PASSED: shipped patch installation/removal and exception identity; not live callback order.");
    }
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Render-order observer check failed: " + message);
    }
}
