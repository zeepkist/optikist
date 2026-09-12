using System;
using System.Reflection;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Real normal-camera-loop fixture. Readback is test-only and also drains GPU work
// before the next frame can recreate or dispose its context/resources.
public sealed class FsrSceneSession : IDisposable
{
    private Camera _camera;
    private Fsr31RenderSession _session => _owner.Active;
    private readonly Fsr31SessionOwner _owner;
    private Fsr31CameraPipeline _pipeline;
    private int _desiredWidth, _desiredHeight;
    private Fsr31InputPreparation _inputs => _session.Inputs;
    private RenderTexture _output => _session.Output;
    private RenderTexture _opaque => _session.OpaqueColour;
    private bool _expectedReset;
    private CommandBuffer _capture;
    private Matrix4x4 _unjittered;
    private int _frame, _rendered = -1, _validated = -1;
    private Exception _failure;
    private UpscalingHxComposite _hx;
    private UpscalingHxFrameState _hxState;
    private IDisposable _hxHook;
    private IDisposable _hxAwakeGuard;
    private Material _hxMaterial;
    private FieldInfo _hxMaterialField;
    private object _oldHxMaterial;
    private int _bypassed = -1;
    public FsrSceneSession(Fsr3UpscalerShaders shaders, ComputeShader prepare)
    { _owner = new Fsr31SessionOwner(new Fsr31Backend(shaders), prepare); }
    public static void Attach(TemporalSequence sequence, object postProcessing, Fsr3UpscalerShaders shaders, ComputeShader prepareShader, Action releaseShaders)
    {
        var type = postProcessing.GetType();
        var fsr = new FsrSceneSession(shaders, prepareShader);
        fsr._pipeline = new Fsr31CameraPipeline(fsr._owner);
        sequence.AcquireReconstructionCamera = fsr.AcquireCamera;
        sequence.CompleteReconstructionCamera = fsr.CompleteCamera;
        sequence.InvalidateReconstructionCamera = () => fsr._pipeline.Invalidate(UpscalingResetReason.ResourcesRecreated);
        type.GetMethod("ConfigureReconstruction").Invoke(postProcessing, new object[] {
            (Action<CommandBuffer, RenderTargetIdentifier, RenderTexture>)fsr.Record,
            (Action<RenderTexture, RenderTexture>)fsr.ValidatePresented });
        var init = sequence.InitializePostProcessing; var prepare = sequence.PreparePostProcessing;
        var validate = sequence.ValidatePostProcessing; var dispose = sequence.DisposePostProcessing;
        sequence.InitializePostProcessing = camera => {
            init(camera); fsr.Initialize(camera);
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fsrHxFixture") >= 0) fsr.InitializeHx(type.Assembly);
        };
        sequence.PreparePostProcessing = (w, h, frame) => { fsr.Prepare(w, h, frame); prepare(w, h, frame); };
        sequence.ValidatePostProcessing = () => { validate(); fsr.Validate(); };
        sequence.DisposePostProcessing = () => { dispose(); fsr.Dispose(); releaseShaders(); };
        sequence.FsrPostProcessing = true; sequence.CameraRotationChecks = true;
        sequence.ValidatePreparedInputs = fsr.ValidateInputs;
        sequence.PrepareReconstructionHistory = fsr.SetHistoryReset;
        sequence.GetRasterSource = (Func<RenderTexture>)Delegate.CreateDelegate(typeof(Func<RenderTexture>), postProcessing, "GetSceneInput");
    }
    public void Initialize(Camera camera) { _camera = camera; _unjittered = camera.projectionMatrix; }
    private void InitializeHx(Assembly hookAssembly)
    {
        var assembly = Assembly.LoadFrom(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\HxVolumetricLighting.dll");
        var type = assembly.GetType("HxVolumetricCamera", true);
        var hx = (Behaviour)_camera.gameObject.AddComponent(type); hx.enabled = false; // No real Hx lighting setup in fixture.
        _hxAwakeGuard = (IDisposable)Activator.CreateInstance(hookAssembly.GetType("HxAwakeFixture", true), new object[] { hx });
        var normal = (Behaviour)_camera.gameObject.AddComponent(assembly.GetType("HxVolumetricImageEffect", true));
        type.GetField("callBackImageEffect").SetValue(hx, normal);
        _hxMaterialField = type.GetField("ApplyMaterial"); _oldHxMaterial = _hxMaterialField.GetValue(null);
        _hxMaterial = new Material(Shader.Find("Hidden/Optikist/GateA/HxCompositeFixture"));
        _hxMaterialField.SetValue(null, _hxMaterial);
        _hx = new UpscalingHxComposite(hx, _camera); _hxState = new UpscalingHxFrameState();
        Component layer = null;
        foreach (var component in _camera.GetComponents<Component>())
            if (component.GetType().FullName == "UnityEngine.Rendering.PostProcessing.PostProcessLayer") layer = component;
        _hxHook = (IDisposable)Activator.CreateInstance(hookAssembly.GetType("ZeepCentraal.Optikist.UpscalingHxLateHook", true), new object[] {
            hx, layer, (Func<int, bool>)(frame => { bool skip = _hxState.ConsumeLate(frame); if (skip) _bypassed = frame; return skip; }),
            (Action<int>)(frame => _hxState.ConfirmPostProcessingSubmitted(frame)), (Func<bool>)(() => _hxState.Pending) });
    }
    public void Prepare(int width, int height, int frame)
    {
        if (_rendered != _validated) throw new InvalidOperationException("FSR previous frame was not validated before recreation.");
        _frame = frame;
        _owner.Poll();
        if (_pipeline != null) { _desiredWidth = width; _desiredHeight = height; return; }
        if (_session != null && _inputs.Width == width && _inputs.Height == height) return;
        Release();
        if (!_owner.ApplyAtFrameBoundary(Upscaler.Fsr31,
            new UpscalingContextDescription(_camera.GetInstanceID(), width * 2, height * 2, UpscalingQuality.Performance)))
            throw new InvalidOperationException(_owner.UnavailableReason);
        _capture = new CommandBuffer { name = "Gate A opaque colour before transparency" };
        _capture.Blit(BuiltinRenderTextureType.CameraTarget, _opaque);
        _camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _capture);
    }
    public void Render(RenderTexture source)
    {
        try
        {
            if (_frame != Time.frameCount || _rendered == _frame) throw new InvalidOperationException("Unexpected FSR scene callback.");
            using (var commands = new CommandBuffer { name = "Gate A moving scene FSR" })
            {
                Record(commands, source, null);
                Graphics.ExecuteCommandBuffer(commands);
            }
        }
        catch (Exception exception) { _failure = exception; }
    }
    public void Record(CommandBuffer commands, RenderTargetIdentifier source, RenderTexture destination)
    {
                if (_frame != Time.frameCount || _rendered == _frame) throw new InvalidOperationException("Unexpected FSR recording frame.");
                if (_pipeline != null)
                {
                    _pipeline.Record(commands, source, QualitySettings.activeColorSpace == ColorSpace.Gamma, _hx);
                    if (_hxState != null) _hxState.Record(_frame);
                    var postInput = _session.PreparePostProcessInput(commands, QualitySettings.activeColorSpace == ColorSpace.Gamma);
                    if (destination != null) commands.Blit(postInput, destination);
                    _pipeline.Seal(commands); _rendered = _frame;
                    return;
                }
                var projection = _camera.projectionMatrix;
                _session.Record(commands, new UpscalingFrame
                {
                    CameraId = _camera.GetInstanceID(), FrameId = _frame, InputWidth = _inputs.Width, InputHeight = _inputs.Height,
                    OutputWidth = _output.width, OutputHeight = _output.height,
                    Colour = source, OpaqueColour = _opaque, Depth = BuiltinRenderTextureType.CameraTarget, Motion = BuiltinRenderTextureType.MotionVectors, Output = _output,
                    CameraNear = _camera.nearClipPlane, CameraFar = _camera.farClipPlane, VerticalFovRadians = _camera.fieldOfView * Mathf.Deg2Rad,
                    // Perspective m32=-1: positive clip translation produces negative m02/m12.
                    Jitter = new Vector2((_unjittered.m02 - projection.m02) * _inputs.Width / 2, (_unjittered.m12 - projection.m12) * _inputs.Height / 2),
                    FrameTimeSeconds = Mathf.Max(.0001f, Time.unscaledDeltaTime)
                }, QualitySettings.activeColorSpace == ColorSpace.Gamma, depthIsAttachment: true, hx: _hx);
                if (_hxState != null) _hxState.Record(_frame);
                if (destination != null) commands.Blit(_output, destination);
                _session.Seal(commands);
            _rendered = _frame;
    }
    public void SetHistoryReset(bool reset)
    {
        _expectedReset = reset;
        if (reset) _session.ResetHistory(UpscalingResetReason.Discontinuity);
    }
    private UpscalingCameraFrame AcquireCamera(Vector2 jitter, int frame)
    {
        if (!_pipeline.Begin(_camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Performance,
            0, frame, false, explicitJitter: jitter, presentationSize: new Vector2Int(_desiredWidth * 2, _desiredHeight * 2), timestampSeconds: frame / 60.0))
            throw new InvalidOperationException(_pipeline.UnavailableReason);
        if (_inputs.Width != _desiredWidth || _inputs.Height != _desiredHeight) throw new InvalidOperationException("Pipeline raster size mismatch.");
        return _pipeline.Frame;
    }
    private void CompleteCamera(bool invalidate)
    {
        _pipeline.ConfirmSubmitted();
        if (invalidate) _pipeline.Invalidate(UpscalingResetReason.Discontinuity);
        Debug.Log("FSR automatic camera pipeline PASSED: frame=" + _frame + ", camera/targets restored after all consumers, history invalidated=" + invalidate);
    }
    public void ValidatePresented(RenderTexture final, RenderTexture unusedReference)
    {
        var expected = FsrPreparationChecks.Read(_output);
        if (_pipeline != null && QualitySettings.activeColorSpace == ColorSpace.Gamma)
            for (int i = 0; i < expected.Length; i++) for (int c = 0; c < 3; c++)
            {
                float x = Mathf.Max(0, expected[i][c]);
                expected[i][c] = x <= .0031308f ? x * 12.92f : 1.055f * Mathf.Pow(x, 1f / 2.4f) - .055f;
            }
        var actual = FsrPreparationChecks.Read(final);
        if (actual.Length != expected.Length) throw new InvalidOperationException("Post-processing lost FSR output dimensions.");
        for (int i = 0; i < actual.Length; i++) for (int c = 0; c < 3; c++)
            if (float.IsNaN(actual[i][c]) || float.IsInfinity(actual[i][c]) || Mathf.Abs(actual[i][c] - expected[i][c]) > .025f)
                throw new InvalidOperationException($"Post-processing changed FSR fixture output: pixel={i}, channel={c}, expected={expected[i][c]}, actual={actual[i][c]}");
    }
    public void ValidateInputs(RenderTexture independentlyCaptured)
    {
        var reference = FsrPreparationChecks.Read(independentlyCaptured);
        var depth = FsrPreparationChecks.Read(_inputs.Depth);
        var motion = FsrPreparationChecks.Read(_inputs.Motion);
        for (int i = 0; i < reference.Length; i += 113)
        {
            if (float.IsNaN(depth[i].r) || Mathf.Abs(reference[i].r - depth[i].r) > .00001f ||
                float.IsNaN(motion[i].r) || float.IsNaN(motion[i].g) ||
                Mathf.Abs(reference[i].g + motion[i].r) * _inputs.Width > .02f ||
                Mathf.Abs(reference[i].b + motion[i].g) * _inputs.Height > .02f)
                throw new InvalidOperationException($"FSR camera input alignment failed: pixel={i}, reference={reference[i]}, depth={depth[i].r}, motion={motion[i]}");
        }
        Debug.Log("FSR camera input alignment PASSED: independently sampled device depth and signed XY motion.");
    }
    public void Validate()
    {
        if (_failure != null) throw new InvalidOperationException("FSR scene dispatch failed.", _failure);
        if (_rendered != _frame) throw new InvalidOperationException("Missing FSR scene dispatch.");
        if (_pipeline == null) _session.ConfirmSubmitted(); // The pipeline completes after matrix-dependent validation.
        if (_hxState != null)
        {
            if (_hxState.Pending || _bypassed != _frame) throw new InvalidOperationException("Hx original compositor was not bypassed exactly once after post-processing submission.");
            Debug.Log("Hx automatic handoff PASSED: frame=" + _frame + ", post-transparency composition, post-process callback acknowledgement, late bypass.");
        }
        if ((_session.LastResetReason != UpscalingResetReason.None) != _expectedReset)
            throw new InvalidOperationException("Coordinator reset was not propagated to the FSR render session.");
        var input = FsrPreparationChecks.Read(_inputs.Colour);
        var output = FsrPreparationChecks.Read(_output);
        var reactive = FsrPreparationChecks.Read(_inputs.Reactive);
        int marked = 0, opaque = 0; float hdr = 0;
        foreach (var c in reactive) { if (c.r > .05f) marked++; if (c.r < .001f) opaque++; }
        foreach (var c in output) hdr = Mathf.Max(hdr, c.b);
        if (marked < 20 || opaque < reactive.Length / 2 || hdr < 1)
            throw new InvalidOperationException($"FSR transparency/HDR scene failed: reactive={marked}, opaque={opaque}, bluePeak={hdr}");
        Vector2 a = RedCentre(input, _inputs.Width), b = RedCentre(output, _output.width);
        float error = Vector2.Distance(a * 2 + Vector2.one * .5f, b);
        if (error > 4) throw new InvalidOperationException($"FSR moving silhouette drift: {error} output pixels; input={a}, output={b}");
        _validated = _rendered;
        Debug.Log($"FSR moving scene frame PASSED: frame={_frame}, input={_inputs.Width}x{_inputs.Height}, output={_output.width}x{_output.height}, red-centroid-error={error} pixels.");
    }
    private static Vector2 RedCentre(Color[] pixels, int width)
    {
        Vector2 centre = Vector2.zero; int count = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            if (float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b))
                throw new InvalidOperationException("Nonfinite FSR moving scene.");
            // Match the original fixture's 0.1 gamma-space threshold in linear light.
            if (c.r > .010022826f && c.r > 3 * c.g && c.r > 3 * c.b) { centre += new Vector2(i % width, i / width); count++; }
        }
        if (count < 100)
        {
            float maxRed = 0, maxDominantRed = 0;
            foreach (var c in pixels) { maxRed = Mathf.Max(maxRed, c.r); if (c.r > 3 * c.g && c.r > 3 * c.b) maxDominantRed = Mathf.Max(maxDominantRed, c.r); }
            throw new InvalidOperationException($"FSR moving scene lost red fixture: width={width}, count={count}, maxRed={maxRed}, maxDominantRed={maxDominantRed}");
        }
        return centre / count;
    }
    private void Release()
    {
        if (_capture != null) { _camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _capture); _capture.Dispose(); _capture = null; }
        if (_session != null) _owner.ApplyAtFrameBoundary(Upscaler.Off, new UpscalingContextDescription(1, 64, 64, UpscalingQuality.Quality));
    }
    public void Dispose()
    {
        if (_pipeline != null)
        {
            _pipeline.BeginShutdown(); AsyncGPUReadback.WaitAllRequests();
            if (!_pipeline.TryFinishShutdown()) throw new InvalidOperationException("Pipeline did not drain.");
        }
        else { Release(); _owner.BeginShutdown(); AsyncGPUReadback.WaitAllRequests(); _owner.Dispose(); } // Harness-only drain.
        _hxHook?.Dispose(); _hxHook = null;
        _hxAwakeGuard?.Dispose(); _hxAwakeGuard = null;
        if (_hxMaterialField != null) _hxMaterialField.SetValue(null, _oldHxMaterial);
        if (_hxMaterial != null) UnityEngine.Object.DestroyImmediate(_hxMaterial);
    }
}
