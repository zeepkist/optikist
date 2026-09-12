using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class PostProcessingContractHarness
{
    public static void Validate()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-postProcessingAssembly");
        if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing shipped assembly path.");
        // Read the installed DLL; never install or overwrite a post-processing assembly.
        Assembly assembly = Assembly.LoadFrom(args[index + 1]);
        var contract = new UpscalingPostProcessContract(assembly);
        Debug.Log($"Post-processing layout validated: SHA256={UpscalingPostProcessContract.AssemblySha256}, TAA predicate IL offset={contract.TemporalPredicateOffset}");
        Type type = assembly.GetType("UnityEngine.Rendering.PostProcessing.PostProcessRenderContext", true);
        MethodInfo descriptorMethod = type.GetMethod("GetDescriptor", BindingFlags.Instance | BindingFlags.NonPublic);
        if (descriptorMethod == null) throw new InvalidOperationException("Descriptor accessor missing.");
        var camera = new GameObject("Post-processing contract camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.allowDynamicResolution = false;
        try
        {
            foreach (int width in new[] { 640, 960, 640 })
            {
                var target = new RenderTexture(width, width * 9 / 16, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                try
                {
                    if (!target.Create()) throw new InvalidOperationException("Contract target creation failed.");
                    camera.targetTexture = target;
                    object context = Activator.CreateInstance(type);
                    type.GetMethod("Reset").Invoke(context, null);
                    Reject(() => contract.BeginOutput(context, new RenderTargetIdentifier(2), 1280, 720), "uninitialized context");
                    type.GetProperty("camera").SetValue(context, camera);
                    var originalSource = new RenderTargetIdentifier(101);
                    var destination = new RenderTargetIdentifier(202);
                    type.GetProperty("source").SetValue(context, originalSource);
                    type.GetProperty("destination").SetValue(context, destination);
                    var before = Descriptor(descriptorMethod, context);
                    var updated = new RenderTargetIdentifier(303);
                    using (var lease = contract.BeginOutput(context, updated, width * 2, target.height * 2))
                    {
                        CheckSizes(type, context, width * 2, target.height * 2);
                        Require(type.GetProperty("source").GetValue(context).Equals(updated), "output source");
                        Require(type.GetProperty("destination").GetValue(context).Equals(destination), "destination preserved");
                        var expected = before; expected.width *= 2; expected.height *= 2;
                        Require(Descriptor(descriptorMethod, context).Equals(expected), "downstream descriptor including unchanged flags");
                        Reject(() => contract.BeginOutput(context, updated, width * 2, target.height * 2), "nested context ownership");
                        lease.Dispose(); // An additional Dispose at the using boundary must be harmless.
                    }
                    CheckRestored(type, descriptorMethod, context, before, originalSource, destination);
                    try
                    {
                        using (contract.BeginOutput(context, updated, width * 2, target.height * 2))
                            throw new InjectedFailure();
                    }
                    catch (InjectedFailure) { }
                    CheckRestored(type, descriptorMethod, context, before, originalSource, destination);
                    Reject(() => contract.BeginOutput(context, updated, 0, 720), "invalid output dimensions");
                    CheckRestored(type, descriptorMethod, context, before, originalSource, destination);
                    Debug.Log($"Post-processing context resize/rollback PASSED: {width}x{target.height} -> {width * 2}x{target.height * 2}");
                }
                finally { camera.targetTexture = null; target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            }
            Reject(() => new UpscalingPostProcessContract(typeof(Camera).Assembly), "unrecognized assembly hash");
            Debug.Log($"Upscaling harness post-processing-contract gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally { UnityEngine.Object.DestroyImmediate(camera.gameObject); }
    }

    private sealed class InjectedFailure : Exception { }
    private static RenderTextureDescriptor Descriptor(MethodInfo method, object context)
    {
        return (RenderTextureDescriptor)method.Invoke(context, new object[] { 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear });
    }
    private static void CheckRestored(Type type, MethodInfo method, object context, RenderTextureDescriptor before,
        RenderTargetIdentifier source, RenderTargetIdentifier destination)
    {
        CheckSizes(type, context, before.width, before.height);
        Require(Descriptor(method, context).Equals(before), "descriptor restoration");
        Require(type.GetProperty("source").GetValue(context).Equals(source), "source restoration");
        Require(type.GetProperty("destination").GetValue(context).Equals(destination), "destination restoration");
    }
    private static void CheckSizes(Type type, object context, int width, int height)
    {
        foreach (string name in new[] { "width", "screenWidth" }) Require((int)type.GetProperty(name).GetValue(context) == width, name);
        foreach (string name in new[] { "height", "screenHeight" }) Require((int)type.GetProperty(name).GetValue(context) == height, name);
    }
    private static void Require(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Post-processing contract FAILED: " + label);
    }
    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (NotSupportedException) { return; }
        catch (InvalidOperationException) { return; }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Post-processing contract FAILED: did not reject " + label);
    }
}
