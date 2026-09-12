using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class PostProcessingRenderChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    public static void Validate(string shippedAssembly)
    {
        Run(shippedAssembly, false);
    }
    public static void ValidateAntialiasing(string shippedAssembly)
    {
        Run(shippedAssembly, true);
    }
    public static void ValidateComposition(string shippedAssembly, Action<RenderTexture> composeUi)
    {
        if (composeUi == null) throw new ArgumentNullException(nameof(composeUi));
        Run(shippedAssembly, true, composeUi);
    }
    private static void Run(string shippedAssembly, bool testAa, Action<RenderTexture> composeUi = null)
    {
        var assembly = Assembly.LoadFrom(shippedAssembly);
        var contract = new UpscalingPostProcessContract(assembly);
        var layerType = contract.RenderMethod.DeclaringType;
        var contextType = contract.TemporalPredicate.DeclaringType;
        var resourcesType = assembly.GetType("UnityEngine.Rendering.PostProcessing.PostProcessResources", true);
        var shader = Shader.Find("Hidden/Optikist/GateA/PostProcessCopy");
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("Post-process copy fixture unavailable.");
        var resources = ScriptableObject.CreateInstance(resourcesType);
        var shadersField = resourcesType.GetField("shaders");
        object shaders = Activator.CreateInstance(shadersField.FieldType);
        foreach (var field in shaders.GetType().GetFields()) if (field.FieldType == typeof(Shader)) field.SetValue(shaders, shader);
        shadersField.SetValue(resources, shaders);
        var computes = resourcesType.GetField("computeShaders");
        computes.SetValue(resources, Activator.CreateInstance(computes.FieldType));
        resourcesType.GetField("blueNoise64").SetValue(resources, new[] { Texture2D.whiteTexture });
        resourcesType.GetField("blueNoise256").SetValue(resources, new[] { Texture2D.whiteTexture });
        var owner = new GameObject("Shipped Render fixture");
        owner.SetActive(false); // Lifecycle is invoked explicitly; no automatic camera render.
        var camera = owner.AddComponent<Camera>();
        camera.enabled = false; camera.allowDynamicResolution = false;
        var layer = owner.AddComponent(layerType);
        bool initialized = false;
        UpscalingPostProcessHook hook = null;
        int uiFrames = 0;
        try
        {
            layerType.GetMethod("Init").Invoke(layer, new object[] { resources });
            layerType.GetMethod("OnEnable", Instance).Invoke(layer, null);
            initialized = true;
            layerType.GetField("stopNaNPropagation").SetValue(layer, false);
            layerType.GetField("breakBeforeColorGrading").SetValue(layer, true);
            var aa = layerType.GetField("antialiasingMode");
            aa.SetValue(layer, Enum.Parse(aa.FieldType, "None"));
            var bundles = (IDictionary)layerType.GetField("m_Bundles", Instance).GetValue(layer);
            foreach (object bundle in bundles.Values)
            {
                object settings = bundle.GetType().GetProperty("settings").GetValue(bundle);
                object enabled = settings.GetType().GetField("enabled").GetValue(settings);
                enabled.GetType().GetField("value").SetValue(enabled, false);
            }
            foreach (int width in new[] { 640, 960, 640 })
            {
                var input = Target(width, width * 9 / 16);
                var reconstructed = Target(width * 2, width * 9 / 8);
                var output = Target(width * 2, width * 9 / 8);
                var pattern = new Texture2D(2, 2, TextureFormat.RGBAFloat, false, true);
                Color[] colours = { new Color(4, 0, 0, 1), new Color(0, 2, 0, 1), new Color(0, 0, 3, 1), new Color(2, 1, 0, 1) };
                pattern.SetPixels(colours); pattern.Apply(); pattern.filterMode = FilterMode.Point;
                try
                {
                    Graphics.Blit(pattern, input);
                    CheckPixels(input, colours, 1f);
                    Debug.Log($"Shipped Render input orientation/HDR PASSED: input={width}");
                    camera.targetTexture = input;
                    Color[] baseline = null;
                    // Unpatched baseline, installed-but-unarmed, then armed reconstruction.
                    for (int mode = 0; mode < (testAa ? 7 : 3); mode++)
                    {
                        Debug.Log($"Shipped Render BEGIN: input={width}, mode={mode} (0=unpatched, 1=inactive, 2=armed)");
                        if (mode == 1) hook = new UpscalingPostProcessHook(contract);
                        using (var commands = new CommandBuffer { name = "Gate A full shipped Render" })
                        {
                            float oldWidth = Shader.GetGlobalFloat("_GateOutputWidth");
                            float oldNoise = Shader.GetGlobalFloat("_GateNoiseWidth");
                            commands.SetGlobalFloat("_GateOutputWidth", output.width);
                            commands.SetGlobalFloat("_GateNoiseWidth", Texture2D.whiteTexture.width);
                            object context = Activator.CreateInstance(contextType);
                            contextType.GetMethod("Reset").Invoke(context, null);
                            Set(context, "camera", camera); Set(context, "command", commands);
                            Set(context, "source", new RenderTargetIdentifier(input));
                            Set(context, "destination", new RenderTargetIdentifier(output));
                            Set(context, "sourceFormat", RenderTextureFormat.ARGBHalf);
                            bool reconstruct = mode >= 2;
                            object savedLayerAa = Enum.ToObject(aa.FieldType, testAa && reconstruct ? Math.Min(mode - 2, 3) : 0);
                            object savedContextAa = Enum.ToObject(aa.FieldType, testAa && reconstruct ? (Math.Min(mode - 2, 3) + 1) % 4 : 0);
                            aa.SetValue(layer, savedLayerAa);
                            Set(context, "antialiasing", savedContextAa);
                            IDisposable aaLease = null;
                            IDisposable armed = null;
                            int calls = 0;
                            var injected = new InvalidOperationException("Injected reconstruction failure");
                            try
                            {
                                if (testAa && reconstruct)
                                {
                                    aaLease = contract.SuspendAntialiasing(layer, context);
                                    try
                                    {
                                        using (contract.SuspendAntialiasing(layer, context)) { }
                                        throw new Exception("Duplicate AA ownership was accepted.");
                                    }
                                    catch (InvalidOperationException) { }
                                }
                                layerType.GetMethod("SetupContext", Instance).Invoke(layer, new[] { context });
                                layerType.GetField("m_SettingsUpdateNeeded", Instance).SetValue(layer, false);
                                if (reconstruct) Set(context, "destination", new RenderTargetIdentifier(input));
                                armed = reconstruct ? new UpscalingPostProcessTransaction(contract, hook, context, output, (buffer, source) =>
                                {
                                    calls++;
                                    Require(Convert.ToInt32(aa.GetValue(layer)) == 0 &&
                                        Convert.ToInt32(contextType.GetProperty("antialiasing").GetValue(context)) == 0, "competing AA disabled at insertion");
                                    if (testAa && mode == 6) throw injected;
                                    commands.Blit(input, reconstructed);
                                    return new RenderTargetIdentifier(reconstructed);
                                }) : null;
                                // Execute the actual patched method, not AtTemporalPoint/FinalizeFrame helpers.
                                contract.RenderMethod.Invoke(layer, new[] { context });
                                Require(!testAa || mode != 6, "injected callback must throw");
                                Require(calls == (reconstruct ? 1 : 0), "submission count");
                                Require((int)contextType.GetProperty("width").GetValue(context) == width, "finalizer width restoration");
                                if (reconstruct) Require(contextType.GetProperty("source").GetValue(context).Equals(new RenderTargetIdentifier(input)), "finalizer source restoration");
                                commands.SetGlobalFloat("_GateOutputWidth", oldWidth);
                                commands.SetGlobalFloat("_GateNoiseWidth", oldNoise);
                                Graphics.ExecuteCommandBuffer(commands);
                                Color[] pixels = CheckPixels(output, colours, reconstruct ? 1f : .5f);
                                if (mode == 0) baseline = pixels;
                                if (mode == 1)
                                    for (int p = 0; p < pixels.Length; p++)
                                        for (int channel = 0; channel < 4; channel++)
                                            if (Mathf.Abs(pixels[p][channel] - baseline[p][channel]) >= .001f)
                                                throw new InvalidOperationException($"Inactive-hook pixel equivalence FAILED: pixel={p}, channel={channel}");
                                Debug.Log($"Shipped Render pixels PASSED: input={width}, mode={mode}, submissions={calls}");
                                if (composeUi != null && reconstruct)
                                {
                                    composeUi(output);
                                    uiFrames++;
                                }
                            }
                            catch (TargetInvocationException exception) when (testAa && mode == 6 && ReferenceEquals(exception.InnerException, injected))
                            {
                                Require(calls == 1, "failed reconstruction ran once");
                                Debug.Log($"Shipped Render injected failure preserved: input={width}");
                            }
                            finally
                            {
                                try { armed?.Dispose(); }
                                finally { aaLease?.Dispose(); }
                            }
                            if (reconstruct) Require(contextType.GetProperty("destination").GetValue(context).Equals(new RenderTargetIdentifier(input)), "transaction destination restored after success/failure");
                            if (testAa && reconstruct)
                            {
                                Require(aa.GetValue(layer).Equals(savedLayerAa) &&
                                    contextType.GetProperty("antialiasing").GetValue(context).Equals(savedContextAa), "exact independent AA restoration");
                                aaLease.Dispose(); // Idempotent after success or failure.
                                Debug.Log($"Post-process AA restoration PASSED: input={width}, layer={savedLayerAa}, context={savedContextAa}, failure={mode == 6}");
                            }
                        }
                    }
                }
                finally
                {
                    hook?.Dispose(); hook = null; camera.targetTexture = null;
                    foreach (var target in new[] { input, reconstructed, output }) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
                    UnityEngine.Object.DestroyImmediate(pattern);
                }
            }
            if (composeUi != null) Require(uiFrames == 12, "all twelve reconstructed outputs received UI composition");
            string gate = composeUi != null ? "post-processing-composition" :
                (testAa ? "post-processing-antialiasing" : "post-processing-render");
            Debug.Log($"Upscaling harness {gate} gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally
        {
            hook?.Dispose();
            if (initialized) layerType.GetMethod("OnDisable", Instance).Invoke(layer, null);
            UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(resources);
        }
    }
    private static void Set(object context, string name, object value) { context.GetType().GetProperty(name).SetValue(context, value); }
    private static RenderTexture Target(int width, int height)
    {
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        if (!target.Create()) throw new InvalidOperationException("Render fixture target creation failed.");
        return target;
    }
    private static Color[] CheckPixels(RenderTexture target, Color[] expected, float alpha)
    {
        var previous = RenderTexture.active;
        var read = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true);
        try
        {
            RenderTexture.active = target; read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); read.Apply();
            Color[] pixels = read.GetPixels();
            foreach (Color pixel in pixels)
                for (int channel = 0; channel < 4; channel++) Require(!float.IsNaN(pixel[channel]) && !float.IsInfinity(pixel[channel]), "finite output");
            for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
            {
                Color actual = read.GetPixel((2 * x + 1) * target.width / 4, (2 * y + 1) * target.height / 4);
                Color colour = expected[y * 2 + x]; colour.a = alpha;
                for (int channel = 0; channel < 4; channel++)
                    Require(Mathf.Abs(actual[channel] - colour[channel]) < .025f, $"quadrant ({x},{y}) channel={channel}: expected={colour}, actual={actual}");
            }
            return pixels;
        }
        finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(read); }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Shipped Render FAILED: " + message);
    }
}
