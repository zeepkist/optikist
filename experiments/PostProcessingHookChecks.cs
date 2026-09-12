using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Compiled with the production hook/contract; not copied into game plugins.
public static class PostProcessingHookChecks
{
    public static void Validate(string shippedAssembly)
    {
        RenderOrderObservationChecks.Validate(shippedAssembly);
        MotionCaptureChecks.Validate();
        var assembly = Assembly.LoadFrom(shippedAssembly);
        var contract = new UpscalingPostProcessContract(assembly);
        Type type = contract.TemporalPredicate.DeclaringType;
        var context = Activator.CreateInstance(type);
        type.GetMethod("Reset").Invoke(context, null);
        var camera = new GameObject("Temporal hook contract camera").AddComponent<Camera>();
        camera.enabled = false;
        var target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        UpscalingPostProcessHook hook = null;
        IDisposable armed = null;
        try
        {
            if (!target.Create()) throw new InvalidOperationException("Hook test target creation failed.");
            camera.targetTexture = target;
            type.GetProperty("camera").SetValue(context, camera);
            var originalSource = new RenderTargetIdentifier(101);
            type.GetProperty("source").SetValue(context, originalSource);
            hook = new UpscalingPostProcessHook(contract);
            Require(Harmony.GetPatchInfo(contract.RenderMethod).Transpilers.Any(p => p.PatchMethod.DeclaringType == typeof(UpscalingPostProcessHook)), "real Render transpiler installed");
            Require(Harmony.GetPatchInfo(contract.RenderMethod).Finalizers.Any(p => p.PatchMethod.DeclaringType == typeof(UpscalingPostProcessHook)), "real Render finalizer installed");
            bool vanilla = (bool)contract.TemporalPredicate.Invoke(context, null);
            Require(UpscalingPostProcessHook.AtTemporalPoint(context) == vanilla, "inactive predicate equivalence");
            Require(UpscalingPostProcessHook.FinalizeFrame(null, context) == null, "inactive finalizer");
            int submissions = 0;
            armed = hook.Arm(context, () =>
            {
                submissions++;
                return contract.BeginOutput(context, new RenderTargetIdentifier(303), 1280, 720);
            });
            Reject(() => hook.Arm(context, () => null), "duplicate arm");
            Reject(() => hook.Dispose(), "unpatch with pending frame");
            Require(!UpscalingPostProcessHook.AtTemporalPoint(context) && submissions == 1, "one reconstruction skips vanilla TAA");
            Require((int)type.GetProperty("width").GetValue(context) == 1280, "output remains active for downstream effects");
            Reject(() => UpscalingPostProcessHook.AtTemporalPoint(context), "duplicate submission");
            var failure = new InvalidOperationException("Injected downstream failure");
            Require(ReferenceEquals(UpscalingPostProcessHook.FinalizeFrame(failure, context), failure), "original exception preserved");
            Restored(type, context, originalSource);
            armed.Dispose(); armed = null;

            armed = hook.Arm(context, () => contract.BeginOutput(context, new RenderTargetIdentifier(404), 1280, 720));
            Require(!UpscalingPostProcessHook.AtTemporalPoint(context), "successful reconstruction");
            Require(UpscalingPostProcessHook.FinalizeFrame(null, context) == null, "successful finalization");
            Restored(type, context, originalSource);
            armed.Dispose(); armed = null;

            armed = hook.Arm(context, () => { throw failure; });
            try { UpscalingPostProcessHook.AtTemporalPoint(context); throw new Exception("Callback failed to throw."); }
            catch (InvalidOperationException exception) { Require(ReferenceEquals(exception, failure), "callback exception unchanged"); }
            Require(ReferenceEquals(UpscalingPostProcessHook.FinalizeFrame(failure, context), failure), "callback failure cleanup");
            Restored(type, context, originalSource);
            armed.Dispose(); armed = null;

            armed = hook.Arm(context, () => { submissions++; return null; });
            Require(UpscalingPostProcessHook.FinalizeFrame(null, context) is InvalidOperationException, "missing insertion point fails closed");
            Require(submissions == 1, "missed insertion did not submit");
            armed.Dispose(); armed = null;
            hook.Dispose(); hook.Dispose(); hook = null;
            var patches = Harmony.GetPatchInfo(contract.RenderMethod);
            Require(patches == null || !patches.Owners.Contains("zeepcentraal.optikist.upscaling.temporal-hook"), "owned patches removed");
            Debug.Log($"Upscaling harness post-processing-hook gate PASSED: {SystemInfo.graphicsDeviceType}.");
            Debug.Log("Hook protocol/install test only: full PostProcessLayer.Render, pixels, AA and UI are not exercised.");
        }
        finally
        {
            armed?.Dispose(); hook?.Dispose();
            camera.targetTexture = null;
            target.Release(); UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
        }
    }
    private static void Restored(Type type, object context, RenderTargetIdentifier source)
    {
        Require((int)type.GetProperty("width").GetValue(context) == 640 &&
            (int)type.GetProperty("height").GetValue(context) == 360 &&
            type.GetProperty("source").GetValue(context).Equals(source), "context restored after finalizer");
    }
    private static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException("Temporal hook FAILED: " + message);
    }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Temporal hook FAILED: did not reject " + message);
    }
}
