using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;
using HarmonyLib;

// Harness-only sidecar: the camera runs normally; the disabled layer's Render is
// invoked explicitly, avoiding a second legacy pipeline and a second jitter writer.
public sealed class PostProcessingLoopSession : IDisposable
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly UpscalingPostProcessContract _contract;
    private Component _layer;
    private Camera _camera;
    private ScriptableObject _resources;
    private object _context;
    private UpscalingPostProcessHook _hook;
    private UpscalingPostProcessDriver _driver;
    private IDisposable _aa;
    private RenderTexture _output, _reconstructed, _reference;
    private RenderTexture _rawScene;
    private CommandBuffer _rawCapture;
    private Exception _failure;
    private int _prepared = -1, _rendered = -1, _validated = -1;
    private bool _initialized;
    private bool _automatic;
    private static PostProcessingLoopSession _automaticSession;
    private Harmony _automaticHooks;
    private IDisposable _armed;
    private object _destination;
    private int _automaticCalls;
    private float _oldWidth, _oldNoise;
    private Action<CommandBuffer, RenderTargetIdentifier, RenderTexture> _reconstruct;
    private Action<RenderTexture, RenderTexture> _validateReconstruction;
    private bool _useHxTrial;
    private Component _hxFixture;
    private Material _hxMaterial;
    private object _oldHxMaterial;
    private FieldInfo _hxMaterialField;
    private HxAwakeFixture _hxAwake;
    private HxPostProcessingTrial _hxTrial;
    private int _hxCompleted;
    private Action _acquireCamera;
    public void ScheduleCameraAcquisition(Action acquire)
    {
        if (_acquireCamera != null) throw new InvalidOperationException("Previous camera acquisition was not consumed.");
        _acquireCamera = acquire ?? throw new ArgumentNullException(nameof(acquire));
    }
    public void ConfigureHxTrial() => _useHxTrial = true;

    public void ConfigureReconstruction(Action<CommandBuffer, RenderTargetIdentifier, RenderTexture> reconstruct,
        Action<RenderTexture, RenderTexture> validate)
    { _reconstruct = reconstruct ?? throw new ArgumentNullException(nameof(reconstruct)); _validateReconstruction = validate ?? throw new ArgumentNullException(nameof(validate)); }

    public void ConfigureAutomatic() => _automatic = true;

    public PostProcessingLoopSession(string path)
    {
        _contract = new UpscalingPostProcessContract(Assembly.LoadFrom(path));
    }

    public void Initialize(Camera camera)
    {
        _camera = camera;
        if (camera.gameObject.activeInHierarchy) throw new InvalidOperationException("Initialize loop layer before activating camera.");
        Type type = _contract.RenderMethod.DeclaringType;
        Type resourcesType = type.Assembly.GetType("UnityEngine.Rendering.PostProcessing.PostProcessResources", true);
        Shader shader = Shader.Find("Hidden/Optikist/GateA/PostProcessCopy");
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("Loop copy shader unavailable.");
        _resources = ScriptableObject.CreateInstance(resourcesType);
        var shadersField = resourcesType.GetField("shaders");
        object shaders = Activator.CreateInstance(shadersField.FieldType);
        foreach (var field in shaders.GetType().GetFields())
            if (field.FieldType == typeof(Shader)) field.SetValue(shaders, shader);
        if (_automatic)
        {
            // BuiltinBlit uses Unity's blit quad, not the post-stack fullscreen triangle.
            var copy = Shader.Find("Hidden/Optikist/GateA/LegacyCopy");
            if (copy == null || !copy.isSupported) throw new InvalidOperationException("Legacy copy fixture unavailable.");
            ValidateLegacyCopy(copy);
            shaders.GetType().GetField("copyStd").SetValue(shaders, copy);
        }
        shadersField.SetValue(_resources, shaders);
        var computes = resourcesType.GetField("computeShaders");
        computes.SetValue(_resources, Activator.CreateInstance(computes.FieldType));
        resourcesType.GetField("blueNoise64").SetValue(_resources, new[] { Texture2D.whiteTexture });
        resourcesType.GetField("blueNoise256").SetValue(_resources, new[] { Texture2D.whiteTexture });
        _layer = camera.gameObject.AddComponent(type);
        if (_useHxTrial)
        {
            var assembly = Assembly.LoadFrom(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\HxVolumetricLighting.dll");
            var hxType = assembly.GetType("HxVolumetricCamera", true);
            _hxFixture = camera.gameObject.AddComponent(hxType); ((Behaviour)_hxFixture).enabled = false;
            _hxAwake = new HxAwakeFixture(_hxFixture);
            var normal = camera.gameObject.AddComponent(assembly.GetType("HxVolumetricImageEffect", true));
            hxType.GetField("callBackImageEffect").SetValue(_hxFixture, normal);
            _hxMaterialField = hxType.GetField("ApplyMaterial"); _oldHxMaterial = _hxMaterialField.GetValue(null);
            _hxMaterial = new Material(Shader.Find("Hidden/Optikist/GateA/HxCompositeFixture"));
            _hxMaterialField.SetValue(null, _hxMaterial);
        }
        ((Behaviour)_layer).enabled = false;
        type.GetMethod("Init").Invoke(_layer, new object[] { _resources });
        if (_automatic) return; // First Prepare enables it through Unity's real lifecycle.
        type.GetMethod("OnEnable", Flags).Invoke(_layer, null);
        _initialized = true;
        // This owned fixture camera had no other command buffers.
        camera.RemoveAllCommandBuffers();
        ConfigureLayer();
    }

    private void ConfigureLayer()
    {
        Type type = _layer.GetType();
        type.GetField("stopNaNPropagation").SetValue(_layer, false);
        type.GetField("breakBeforeColorGrading").SetValue(_layer, true);
        var aaField = type.GetField("antialiasingMode");
        aaField.SetValue(_layer, Enum.ToObject(aaField.FieldType, 3));
        foreach (object bundle in ((IDictionary)type.GetField("m_Bundles", Flags).GetValue(_layer)).Values)
        {
            object settings = bundle.GetType().GetProperty("settings").GetValue(bundle);
            object enabled = settings.GetType().GetField("enabled").GetValue(settings);
            enabled.GetType().GetField("value").SetValue(enabled, false);
        }
        _context = _automatic ? type.GetField("m_CurrentContext", Flags).GetValue(_layer)
            : Activator.CreateInstance(_contract.TemporalPredicate.DeclaringType);
        _context.GetType().GetMethod("Reset").Invoke(_context, null);
        Set("camera", _camera);
        _aa = _contract.SuspendAntialiasing(_layer, _context);
        if (_useHxTrial) _hxTrial = new HxPostProcessingTrial(_hxFixture, _layer);
        else if (_automatic)
        {
            _driver = new UpscalingPostProcessDriver(_layer, _camera, frame => {
                if (_prepared != frame || _prepared == _validated) throw new InvalidOperationException("Driver acquired an unprepared fixture frame.");
                var acquire = _acquireCamera; _acquireCamera = null;
                acquire?.Invoke();
                return true;
            }, context => { BeforeAutomaticRender(_layer, context); return _armed; }, context => AfterAutomaticRender(_layer));
            _hook = _driver.TemporalHook;
        }
        else _hook = new UpscalingPostProcessHook(_contract);
    }

    public void Prepare(int width, int height, int frame)
    {
        if (_prepared != _validated) throw new InvalidOperationException("Previous loop frame not validated.");
        if (_automatic && !_initialized)
        {
            if (_automaticSession != null) throw new InvalidOperationException("Automatic fixture already owned.");
            ((Behaviour)_layer).enabled = true;
            _initialized = true;
            ConfigureLayer();
            _automaticSession = this;
            _automaticHooks = new Harmony("optikist.gatea.automatic-fixture");
            _automaticHooks.Patch(_layer.GetType().GetMethod("BuildCommandBuffers", Flags),
                prefix: new HarmonyMethod(typeof(PostProcessingLoopSession), nameof(BeforeBuild)));
            if (_driver == null) _automaticHooks.Patch(_contract.RenderMethod,
                prefix: new HarmonyMethod(typeof(PostProcessingLoopSession), nameof(BeforeAutomaticRender)),
                postfix: new HarmonyMethod(typeof(PostProcessingLoopSession), nameof(AfterAutomaticRender)));
        }
        if (_output == null || _output.width != width * 2 || _output.height != height * 2)
        {
            ReleaseTargets();
            _output = Target(width * 2, height * 2);
            _reconstructed = Target(width * 2, height * 2);
            _reference = Target(width * 2, height * 2);
            if (_automatic)
            {
                _rawScene = Target(width, height);
                // Before the shipped BeforeImageEffects buffer: independent of its
                // initial copy shader and all temporal-hook command recording.
                _rawCapture = new CommandBuffer { name = "Gate A independent scene colour" };
                _rawCapture.Blit(BuiltinRenderTextureType.CameraTarget, _rawScene);
                _camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _rawCapture);
            }
        }
        _prepared = frame;
    }

    public RenderTexture GetOutput() => _output;
    public RenderTexture GetSceneInput() => _rawScene;

    private static void BeforeBuild(object __instance)
    {
        var session = _automaticSession;
        if (session != null && ReferenceEquals(__instance, session._layer))
            session._layer.GetType().GetField("m_SettingsUpdateNeeded", Flags).SetValue(session._layer, false);
    }

    private static void BeforeAutomaticRender(object __instance, object __0)
    {
        var s = _automaticSession;
        if (s == null || !ReferenceEquals(__instance, s._layer)) return;
        if (!ReferenceEquals(__0, s._context) || s._prepared != Time.frameCount || s._armed != null)
            throw new InvalidOperationException("Unexpected automatic Render context/frame.");
        var commands = (CommandBuffer)s.Get("command");
        s._destination = s.Get("destination");
        s._oldWidth = Shader.GetGlobalFloat("_GateOutputWidth");
        s._oldNoise = Shader.GetGlobalFloat("_GateNoiseWidth");
        commands.SetGlobalFloat("_GateOutputWidth", s._output.width);
        commands.SetGlobalFloat("_GateNoiseWidth", Texture2D.whiteTexture.width);
        s._automaticCalls = 0;
        if (s._hxTrial != null)
        {
            s.Set("destination", new RenderTargetIdentifier(s._output));
            commands.Blit((RenderTargetIdentifier)s.Get("source"), s._reference, s._hxMaterial, 2);
            s._automaticCalls = 1;
            return; // The actual diagnostic controller owns temporal insertion.
        }
        s._armed = new UpscalingPostProcessTransaction(s._contract, s._hook, __0, s._output, (buffer, source) =>
        {
            s._automaticCalls++;
            commands.Blit(source, s._reference);
            if (s._reconstruct != null) s._reconstruct(commands, source, s._reconstructed);
            else commands.Blit(source, s._reconstructed);
            return new RenderTargetIdentifier(s._reconstructed);
        });
    }

    private static void AfterAutomaticRender(object __instance)
    {
        var s = _automaticSession;
        if (s == null || !ReferenceEquals(__instance, s._layer)) return;
        var commands = (CommandBuffer)s.Get("command");
        // Keep the original low-resolution camera target meaningful for temporal probes.
        // The full-resolution output is preserved separately for validation and UI.
        commands.Blit(s._output, (RenderTargetIdentifier)s._destination);
        commands.SetGlobalFloat("_GateOutputWidth", s._oldWidth);
        commands.SetGlobalFloat("_GateNoiseWidth", s._oldNoise);
        s.Set("destination", s._destination);
    }

    public void RenderImage(RenderTexture source)
    {
        try
        {
            if (_automatic)
            {
                if (_prepared != Time.frameCount || _rendered == _prepared || (_armed == null && _hxTrial == null) || _automaticCalls != 1)
                    throw new InvalidOperationException("Automatic layer did not render exactly once before image effects.");
                _armed?.Dispose(); _armed = null;
                if ((int)Get("width") * 2 != _output.width || !Equals(Get("destination"), _destination))
                    throw new InvalidOperationException("Automatic context restoration failed.");
                _rendered = _prepared;
                return;
            }
            if (_prepared != Time.frameCount || _rendered == _prepared)
                throw new InvalidOperationException("Unexpected post-process loop callback.");
            if (source.width * 2 != _output.width || source.height * 2 != _output.height)
                throw new InvalidOperationException("Loop input dimensions differ from coordinator target.");
            using (var commands = new CommandBuffer { name = "Gate A normal-loop shipped Render" })
            {
                Set("camera", _camera); Set("command", commands);
                Set("source", new RenderTargetIdentifier(source));
                Set("destination", new RenderTargetIdentifier(_output));
                Set("sourceFormat", RenderTextureFormat.ARGBHalf);
                Type type = _layer.GetType();
                type.GetMethod("SetupContext", Flags).Invoke(_layer, new[] { _context });
                type.GetField("m_SettingsUpdateNeeded", Flags).SetValue(_layer, false);
                float width = Shader.GetGlobalFloat("_GateOutputWidth"), noise = Shader.GetGlobalFloat("_GateNoiseWidth");
                commands.SetGlobalFloat("_GateOutputWidth", _output.width);
                commands.SetGlobalFloat("_GateNoiseWidth", Texture2D.whiteTexture.width);
                commands.Blit(source, _reference);
                int calls = 0;
                using (_hook.Arm(_context, () =>
                {
                    calls++;
                    if (_reconstruct != null) _reconstruct(commands, source, _reconstructed);
                    else commands.Blit(source, _reconstructed);
                    return _contract.BeginOutput(_context, new RenderTargetIdentifier(_reconstructed), _output.width, _output.height);
                })) _contract.RenderMethod.Invoke(_layer, new[] { _context });
                if (calls != 1 || (int)_context.GetType().GetProperty("width").GetValue(_context) != source.width)
                    throw new InvalidOperationException("Loop insertion/restoration failed.");
                commands.SetGlobalFloat("_GateOutputWidth", width);
                commands.SetGlobalFloat("_GateNoiseWidth", noise);
                Graphics.ExecuteCommandBuffer(commands);
            }
            _rendered = _prepared;
        }
        catch (Exception exception) { _failure = exception; }
    }

    public void Validate()
    {
        if (_failure != null) throw new InvalidOperationException("Normal-loop post-processing failed.", _failure);
        if (_rendered != _prepared) throw new InvalidOperationException("Missing loop render callback.");
        if (_hxTrial != null)
        {
            if (_hxTrial.FailureReason != null || _hxTrial.CompletedFrames != _hxCompleted + 1)
                throw new InvalidOperationException("Hx trial controller failed handoff: " + _hxTrial.FailureReason);
            _hxCompleted++;
            Debug.Log("Hx native-resolution trial PASSED: frame=" + _prepared + ", exactly one composite and late bypass.");
        }
        if (_validateReconstruction != null)
        {
            _validateReconstruction(_output, _reference);
            _validated = _prepared;
            ConfirmDriver();
            Debug.Log($"FSR post-processing insertion/restoration PASSED: frame={_prepared}, output={_output.width}x{_output.height}");
            return;
        }
        Color[] actual = Read(_output), expected = Read(_reference);
        if (_automatic)
        {
            Color[] raw = Read(_rawScene);
            Color[] finalCamera = Read(_camera.targetTexture);
            int rawRed = CountRed(raw), referenceRed = CountRed(expected), outputRed = CountRed(actual), finalRed = CountRed(finalCamera);
            if (rawRed < 100 || referenceRed < 100 || outputRed < 100 || finalRed < 100)
                throw new InvalidOperationException($"Automatic colour chain lost fixture: frame={_prepared}, rawRed={rawRed}, referenceRed={referenceRed}, outputRed={outputRed}, finalCameraRed={finalRed}; " +
                    $"raw={Describe(raw)}, reference={Describe(expected)}, output={Describe(actual)}, finalCamera={Describe(finalCamera)}");
            Debug.Log($"Automatic colour chain PASSED: frame={_prepared}, rawRed={rawRed}, referenceRed={referenceRed}, outputRed={outputRed}, finalCameraRed={finalRed}");
        }
        float peak = 0;
        for (int i = 0; i < actual.Length; i++)
        {
            Color a = actual[i], e = expected[i];
            for (int c = 0; c < 4; c++)
                if (float.IsNaN(a[c]) || float.IsInfinity(a[c]) || float.IsNaN(e[c]) || float.IsInfinity(e[c]))
                    throw new InvalidOperationException("Nonfinite loop output/reference.");
            if (Mathf.Abs(a.r - e.r) > .025f || Mathf.Abs(a.g - e.g) > .025f ||
                // The Hx-only controller preserves input dimensions. The fixture's
                // alpha dimension witness is therefore 1/2 of its oversized target.
                Mathf.Abs(a.b - e.b) > .025f || Mathf.Abs(a.a - (_hxTrial != null ? .5f : 1f)) > .015f)
                throw new InvalidOperationException($"Loop pixel mismatch: frame={_prepared}, pixel={i}, actual={a}, expectedRGB={e}");
            peak = Mathf.Max(peak, Mathf.Max(e.r, Mathf.Max(e.g, e.b)));
        }
        if (peak < .1f) throw new InvalidOperationException("Loop reference was empty.");
        _validated = _prepared;
        ConfirmDriver();
        Debug.Log($"Post-processing loop frame PASSED: frame={_prepared}, output={_output.width}x{_output.height}");
    }

    private void ConfirmDriver()
    {
        if (_driver == null) return;
        _driver.ConfirmFrameCompleted(_prepared);
        Debug.Log("Automatic post-process driver PASSED: frame=" + _prepared + ", pre-cull acquisition, Render transaction/finalizer, explicit output-chain acknowledgement.");
    }

    private static void ValidateLegacyCopy(Shader shader)
    {
        var material = new Material(shader);
        RenderTexture input = null, output = null;
        Texture2D pattern = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            if (!material.HasProperty("_MainTex"))
                throw new InvalidOperationException("Legacy copy material lacks _MainTex; CommandBuffer.Blit would ignore its source.");
            input = Target(8, 8); output = Target(8, 8);
            input.filterMode = FilterMode.Point;
            pattern = new Texture2D(2, 2, TextureFormat.RGBAFloat, false, true);
            pattern.filterMode = FilterMode.Point;
            Color[] colours = { new Color(2, 0, 0, 1), new Color(0, 3, 0, 1), new Color(0, 0, 4, 1), new Color(1, 2, 0, 1) };
            pattern.SetPixels(colours); pattern.Apply();
            Graphics.Blit(pattern, input);
            using (var commands = new CommandBuffer { name = "Gate A legacy copy source binding" })
            {
                // Match the shipped RuntimeUtilities.BuiltinBlit, including CurrentActive.
                commands.SetRenderTarget(output, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                commands.Blit(input, BuiltinRenderTextureType.CurrentActive, material, 0);
                Graphics.ExecuteCommandBuffer(commands);
            }
            Color[] actual = Read(output);
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
            {
                Color expected = colours[(y / 4) * 2 + x / 4];
                for (int channel = 0; channel < 4; channel++)
                {
                    float value = actual[y * 8 + x][channel];
                    if (float.IsNaN(value) || float.IsInfinity(value) || Mathf.Abs(value - expected[channel]) > .025f)
                        throw new InvalidOperationException($"Legacy copy binding/orientation failed: xy={x},{y}, channel={channel}, expected={expected[channel]}, actual={value}");
                }
            }
            Debug.Log("Legacy copy source binding PASSED: asymmetric HDR RGBA, all 64 pixels.");
        }
        finally
        {
            RenderTexture.active = previous;
            foreach (var target in new[] { input, output })
                if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            if (pattern != null) UnityEngine.Object.DestroyImmediate(pattern);
            UnityEngine.Object.DestroyImmediate(material);
        }
    }

    private void Set(string name, object value) => _context.GetType().GetProperty(name).SetValue(_context, value);
    private static int CountRed(Color[] pixels)
    {
        int count = 0;
        foreach (Color c in pixels) if (c.r > .1f && c.r > 3 * c.g && c.r > 3 * c.b) count++;
        return count;
    }
    private static string Describe(Color[] pixels)
    {
        Color min = new Color(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, 0);
        Color max = new Color(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity, 0);
        foreach (Color c in pixels) for (int channel = 0; channel < 3; channel++)
        {
            if (float.IsNaN(c[channel]) || float.IsInfinity(c[channel])) return "nonfinite";
            min[channel] = Mathf.Min(min[channel], c[channel]);
            max[channel] = Mathf.Max(max[channel], c[channel]);
        }
        return $"RGBmin={min},RGBmax={max},centre={pixels[pixels.Length / 2]}";
    }
    private object Get(string name) => _context.GetType().GetProperty(name).GetValue(_context);
    private static RenderTexture Target(int width, int height)
    {
        var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        if (!target.Create()) { UnityEngine.Object.DestroyImmediate(target); throw new InvalidOperationException("Loop target allocation failed."); }
        return target;
    }
    private static Color[] Read(RenderTexture target)
    {
        RenderTexture previous = RenderTexture.active;
        var texture = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true);
        try { RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply(); return texture.GetPixels(); }
        finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(texture); }
    }
    private void ReleaseTargets()
    {
        if (_rawCapture != null)
        {
            _camera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _rawCapture);
            _rawCapture.Dispose(); _rawCapture = null;
        }
        foreach (var target in new[] { _output, _reconstructed, _reference, _rawScene })
            if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
        _output = _reconstructed = _reference = null;
        _rawScene = null;
    }
    public void Dispose()
    {
        _armed?.Dispose(); _armed = null;
        _automaticHooks?.UnpatchSelf(); _automaticHooks = null;
        if (ReferenceEquals(_automaticSession, this)) _automaticSession = null;
        _driver?.Dispose(); _driver = null;
        _hook?.Dispose(); _hook = null;
        _hxTrial?.Dispose(); _hxTrial = null;
        _hxAwake?.Dispose(); _hxAwake = null;
        if (_hxMaterialField != null) _hxMaterialField.SetValue(null, _oldHxMaterial);
        if (_hxMaterial != null) UnityEngine.Object.DestroyImmediate(_hxMaterial);
        _aa?.Dispose(); _aa = null;
        if (_initialized)
        {
            _initialized = false;
            if (_automatic) ((Behaviour)_layer).enabled = false;
            else _layer.GetType().GetMethod("OnDisable", Flags).Invoke(_layer, null);
            foreach (var field in _layer.GetType().GetFields(Flags))
                if (field.FieldType == typeof(CommandBuffer)) (field.GetValue(_layer) as CommandBuffer)?.Dispose();
        }
        ReleaseTargets();
        if (_resources != null) UnityEngine.Object.DestroyImmediate(_resources);
        _resources = null;
    }
}
