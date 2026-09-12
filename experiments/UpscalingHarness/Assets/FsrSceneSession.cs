using System;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Real normal-camera-loop fixture. Readback is test-only and also drains GPU work
// before the next frame can recreate or dispose its context/resources.
public sealed class FsrSceneSession : IDisposable
{
    private readonly Fsr3UpscalerShaders _shaders;
    private readonly ComputeShader _prepareShader;
    private Camera _camera;
    private Fsr31InputPreparation _inputs;
    private IUpscalingContext _context;
    private RenderTexture _output, _opaque;
    private CommandBuffer _capture;
    private Matrix4x4 _unjittered;
    private int _frame, _rendered = -1, _validated = -1;
    private Exception _failure;
    public FsrSceneSession(Fsr3UpscalerShaders shaders, ComputeShader prepare) { _shaders = shaders; _prepareShader = prepare; }
    public void Initialize(Camera camera) { _camera = camera; _unjittered = camera.projectionMatrix; }
    public void Prepare(int width, int height, int frame)
    {
        if (_rendered != _validated) throw new InvalidOperationException("FSR previous frame was not validated before recreation.");
        _frame = frame;
        if (_inputs != null && _inputs.Width == width && _inputs.Height == height) return;
        Release();
        _inputs = new Fsr31InputPreparation(_prepareShader, width, height);
        _context = new Fsr31Backend(_shaders).CreateContext(new UpscalingContextDescription(_camera.GetInstanceID(), width * 2, height * 2, UpscalingQuality.Performance));
        _output = new RenderTexture(width * 2, height * 2, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { enableRandomWrite = true };
        _opaque = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        if (!_output.Create() || !_opaque.Create()) throw new InvalidOperationException("FSR scene target allocation failed.");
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
                _inputs.Record(commands, source, _opaque, BuiltinRenderTextureType.CameraTarget, BuiltinRenderTextureType.MotionVectors,
                    QualitySettings.activeColorSpace == ColorSpace.Gamma, depthIsAttachment: true);
                var projection = _camera.projectionMatrix;
                _context.Submit(commands, new UpscalingFrame
                {
                    CameraId = _camera.GetInstanceID(), FrameId = _frame, InputWidth = _inputs.Width, InputHeight = _inputs.Height,
                    OutputWidth = _output.width, OutputHeight = _output.height,
                    Colour = _inputs.Colour, Depth = _inputs.Depth, Motion = _inputs.Motion, ReactiveMask = _inputs.Reactive, Output = _output,
                    CameraNear = _camera.nearClipPlane, CameraFar = _camera.farClipPlane, VerticalFovRadians = _camera.fieldOfView * Mathf.Deg2Rad,
                    // Perspective m32=-1: positive clip translation produces negative m02/m12.
                    Jitter = new Vector2((_unjittered.m02 - projection.m02) * _inputs.Width / 2, (_unjittered.m12 - projection.m12) * _inputs.Height / 2),
                    FrameTimeSeconds = Mathf.Max(.0001f, Time.unscaledDeltaTime)
                });
                if (destination != null) commands.Blit(_output, destination);
            _rendered = _frame;
    }
    public void ValidatePresented(RenderTexture final, RenderTexture unusedReference)
    {
        var expected = FsrPreparationChecks.Read(_output);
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
        _context?.Dispose(); _context = null; _inputs?.Dispose(); _inputs = null;
        foreach (var texture in new[] { _output, _opaque }) if (texture != null) { texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
        _output = _opaque = null;
    }
    public void Dispose() { Release(); }
}
