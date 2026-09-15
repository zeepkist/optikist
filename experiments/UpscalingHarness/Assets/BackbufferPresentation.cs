using System;
using UnityEngine;
using ZeepCentraal.Optikist;

// Reproduce the shipped order, not the older scene -> UI -> presenter fixture.
// Deliberately retain the small scene depth target through OnRenderImage.
public sealed class GameplayPresentationOrderCheck : MonoBehaviour
{
    private Camera _scene, _ui, _observer;
    private Fsr31GameplayPresenter _presenter;
    private UpscalingOutlineLease _outlineLease;
    private UnityEngine.Rendering.CommandBuffer _outlineBuffer;
    private Material _outlineMaterial;
    private RenderTexture _small, _full;
    private Action<bool> _done;
    private Exception _failure;
    private int _count, _restored = -1;
    private readonly System.Collections.Generic.List<UnityEngine.Object> _uiOwned = new System.Collections.Generic.List<UnityEngine.Object>();
    private Color[] _expectedUi;
    private int _uiCount;
    private bool _idle;
    private int _idleChecked;
    private float _deadline;
    public static void Run(Action<bool> done)
    {
        var check = new GameObject("Gameplay camera-order regression").AddComponent<GameplayPresentationOrderCheck>();
        check._done = done;
        check._deadline = Time.realtimeSinceStartup + 10;
        try
        {
            check._scene = check.gameObject.AddComponent<Camera>();
            check.gameObject.tag = "MainCamera";
            check._scene.depth = -10; check._scene.cullingMask = 0;
            check._scene.renderingPath = RenderingPath.DeferredShading;
            check._scene.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            check._scene.clearFlags = CameraClearFlags.SolidColor;
            check._scene.backgroundColor = Color.red; check._scene.allowMSAA = false;
            // Odd input width exercises the real 1707-wide Quality case too.
            check._small = new RenderTexture(Mathf.CeilToInt(Screen.width / 1.5f) | 1, Mathf.CeilToInt(Screen.height / 1.5f), 24, RenderTextureFormat.ARGBHalf);
            check._full = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGBHalf);
            if (!check._small.Create() || !check._full.Create()) throw new Exception("Camera-order targets unavailable.");
            var outlineType = System.Reflection.Assembly.LoadFile(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\Assembly-CSharp.dll").GetType("UnityOutlineFX", true);
            var outline = check.gameObject.AddComponent(outlineType);
            check._scene.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            check._outlineBuffer = (UnityEngine.Rendering.CommandBuffer)outlineType.GetField("_commandBuffer", flags).GetValue(outline);
            check._outlineMaterial = (Material)outlineType.GetField("_outlineMaterial", flags).GetValue(outline);
            if (check._outlineMaterial.passCount != 5) throw new Exception("Outline fixture requires all five shipped pass indices.");
            check._outlineLease = new UpscalingOutlineLease(check._scene);
            outlineType.GetMethod("AddRenderers").Invoke(outline, new object[] { new System.Collections.Generic.List<Renderer>() });
            check._ui = new GameObject("Later full-size UI camera").AddComponent<Camera>();
            check._ui.depth = 0; check._ui.cullingMask = 1 << 5;
            check._ui.clearFlags = CameraClearFlags.Depth; check._ui.allowMSAA = false;
            check._ui.enabled = false;
            CompositionUiFixture.CreateUi(check._ui, check._uiOwned, out check._expectedUi);
            // Windowed-player end-of-frame readback includes Unity canvas composition.
            // This fixture never runs in editor batchmode.
            check._observer = new GameObject("Readback after UI").AddComponent<Camera>();
            check._observer.depth = 1; check._observer.cullingMask = 0;
            check._observer.clearFlags = CameraClearFlags.Nothing; check._observer.allowMSAA = false;
            check._observer.enabled = false;
            check._observer.gameObject.AddComponent<GameplayPresentationUiCheck>().Verify = check.VerifyUi;
            Canvas.ForceUpdateCanvases();
            check._presenter = Fsr31GameplayPresenter.Create(check._scene, frame => check._count++,
                error => check._failure = error, () =>
                {
                    if (Camera.current == check._scene || check._scene.targetTexture != check._small)
                        throw new Exception("Scene target was restored before its image chain completed.");
                    check._scene.targetTexture = null; check._restored = Time.frameCount;
                });
            check._presenter.BeforeSubmit = () =>
            {
                if (check._presenter.GetComponent<Camera>().renderingPath != RenderingPath.Forward)
                    throw new Exception("Copy-only presenter inherited a deferred renderer.");
                var active = RenderTexture.active; bool srgb = GL.sRGBWrite;
                Fsr31GameplayUiComposition.Render(check._ui, check._full);
                if (RenderTexture.active != active || GL.sRGBWrite != srgb || check._ui.enabled || check._ui.targetTexture != null)
                    throw new Exception("Explicit UI composition failed exact state restoration.");
            };
            check._presenter.IdlePresentation = target =>
            {
                Fsr31GameplayUiComposition.Render(check._ui, target);
                check._restored = Time.frameCount;
            };
            check._presenter.Submitted += check.Verify;
        }
        catch (Exception error) { check._failure = error; if (check._scene != null) check._scene.enabled = false; }
    }
    private void VerifyUi()
    {
        if (_restored != Time.frameCount) return;
        // Allow newly created screen-space canvases to enter Unity's layout/render
        // loop. Require six checked frames afterwards; do not waive pixel checks.
        if (_count <= 2) return;
        var previous = RenderTexture.active;
        var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = _full;
            pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); pixels.Apply();
            var composed = pixels.GetPixels();
            for (int i = 0; !_idle && i < 256; i++) for (int channel = 0; channel < 3; channel++)
                if (Mathf.Abs(composed[(8 + i / 16) * Screen.width + 8 + i % 16][channel] - _expectedUi[i][channel]) > .02f)
                    throw new Exception("Composition UI target mismatch: pixel=" + i + ", display=" + Display.main.renderingWidth + "x" + Display.main.renderingHeight);
            RenderTexture.active = null;
            pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); pixels.Apply();
            var actual = pixels.GetPixels();
            for (int i = 0; i < 256; i++)
            {
                Color expectedScreen = QualitySettings.activeColorSpace == ColorSpace.Linear ? _expectedUi[i].gamma : _expectedUi[i];
                for (int channel = 0; channel < 3; channel++)
                    if (Mathf.Abs(actual[(8 + i / 16) * Screen.width + 8 + i % 16][channel] - expectedScreen[channel]) > .02f)
                        throw new Exception("Later UI lost full-resolution checker: pixel=" + i + ", actual=" + actual[(8 + i / 16) * Screen.width + 8 + i % 16] + ", expected=" + expectedScreen);
            }
            _uiCount++;
            if (_idle) _idleChecked++;
        }
        catch (Exception error)
        {
            _failure = error;
            var capture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = null;
                capture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); capture.Apply();
                RenderTexture.active = _full;
                capture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); capture.Apply();
                using (var file = new System.IO.BinaryWriter(System.IO.File.Create(PresentationPlayer.Argument("-logFile") + ".ppm")))
                {
                    file.Write(System.Text.Encoding.ASCII.GetBytes("P6\n" + Screen.width + " " + Screen.height + "\n255\n"));
                    var all = capture.GetPixels32();
                    for (int y = Screen.height - 1; y >= 0; y--) for (int x = 0; x < Screen.width; x++)
                    { var c = all[y * Screen.width + x]; file.Write(c.r); file.Write(c.g); file.Write(c.b); }
                }
                var canvas = ((GameObject)_uiOwned[0]).GetComponent<Canvas>();
                Debug.Log("UI failure geometry: camera=" + _ui.pixelRect + ", canvas=" + canvas.pixelRect + ", rect=" + canvas.GetComponentInChildren<UnityEngine.UI.RawImage>().rectTransform.rect + ", active=" + canvas.isActiveAndEnabled);
            }
            finally { Destroy(capture); }
        }
        finally { RenderTexture.active = previous; Destroy(pixels); }
    }
    private void OnPreCull()
    {
        if (_small == null) return;
        _scene.targetTexture = _idle ? null : _small;
        if (_idle) _outlineLease?.Restore();
        else _outlineLease?.Prepare(_small);
    }
    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (_idle) { Graphics.Blit(source, destination); return; }
        Graphics.Blit(source, _full);
        Graphics.Blit(source, destination);
        _presenter.Arm(_full, Time.frameCount);
    }
    private void Verify(RenderTexture destination)
    {
        if (_restored != Time.frameCount || _scene.depth >= _presenter.GetComponent<Camera>().depth || _ui.enabled || _ui.targetTexture != null)
            throw new Exception("Gameplay presentation order changed.");
        var previous = RenderTexture.active;
        var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = destination;
            pixel.ReadPixels(new Rect(Screen.width / 2, Screen.height / 2, 1, 1), 0, 0); pixel.Apply();
            Color value = pixel.GetPixel(0, 0);
            if (value.r > .05f || value.g > .05f || value.b < .9f) throw new Exception("Gameplay presentation lost the outline sentinel: " + value);
        }
        finally { RenderTexture.active = previous; Destroy(pixel); }
    }
    private void Update()
    {
        if (Time.realtimeSinceStartup > _deadline) _failure = new Exception("Gameplay camera-order callbacks timed out.");
        if (_failure == null)
        {
            if (_count < 6 || _uiCount < 6) return;
            if (!_idle) { _idle = true; return; }
            if (_idleChecked < 2) return;
            if (_outlineLease.RebuildCount != 2) _failure = new Exception("Outline did not reuse buffers across unchanged frames or restore at fallback.");
        }
        bool success = _failure == null;
        if (_failure != null) Debug.LogException(_failure);
        else Debug.Log("Gameplay presentation order PASSED: low-resolution scene/depth -> explicit full-resolution UI -> presenter; six active and two idle-fallback frames, all UI checker pixels verified.");
        if (success) Debug.Log("Shipped outline camera PASSED: automatic deferred pre-cull, odd-width scene target, real command buffer, final-pass sentinel and exactly two rebuilds across active/fallback frames.");
        if (_scene != null) { _scene.enabled = false; _scene.targetTexture = null; }
        _outlineLease?.Dispose();
        if (_outlineBuffer != null) { _scene.RemoveCommandBuffer(UnityEngine.Rendering.CameraEvent.BeforeImageEffects, _outlineBuffer); _outlineBuffer.Dispose(); }
        if (_outlineMaterial != null) Destroy(_outlineMaterial);
        _presenter?.Close(); if (_ui != null) Destroy(_ui.gameObject);
        if (_observer != null) Destroy(_observer.gameObject);
        foreach (var item in _uiOwned) if (item != null) Destroy(item);
        // Harness readback synchronized each submitted frame before these releases.
        if (_small != null) { _small.Release(); Destroy(_small); }
        if (_full != null) { _full.Release(); Destroy(_full); }
        Destroy(gameObject); _done(success);
    }
}

public sealed class GameplayPresentationUiCheck : MonoBehaviour
{
    public Action Verify;
    private System.Collections.IEnumerator Start()
    {
        while (true)
        {
            yield return new WaitForEndOfFrame();
            Verify?.Invoke();
        }
    }
}

// Harness-only final camera. Readback happens immediately after its final blit;
// no WaitForEndOfFrame coroutine (which is unsuitable for this batch harness).
public sealed class BackbufferPresentation : MonoBehaviour, IDisposable
{
    private Camera _camera;
    private Func<int> _uiFrame;
    private RenderTexture _source, _reference;
    private Color32[] _actual;
    private int _prepared = -1, _rendered = -1, _validated = -1;
    private Exception _failure;
    private Fsr31GameplayPresenter _presenter;
    private int _beforePresentationFrame = -1;

    public static BackbufferPresentation Create(Camera ui, Func<int> uiFrame, Action beforePresentation = null)
    {
        BackbufferPresentation presenter = null;
        var common = Fsr31GameplayPresenter.Create(ui, frame => { },
            error => presenter._failure = error,
            () => { beforePresentation?.Invoke(); presenter._beforePresentationFrame = Time.frameCount; });
        presenter = common.gameObject.AddComponent<BackbufferPresentation>();
        presenter._presenter = common;
        common.Submitted += presenter.ObserveSubmitted;
        presenter._camera = common.GetComponent<Camera>();
        presenter._camera.enabled = false;
        presenter._camera.depth = ui.depth + 1;
        presenter._camera.cullingMask = 0;
        presenter._camera.clearFlags = CameraClearFlags.Depth;
        presenter._camera.allowHDR = false;
        presenter._camera.allowMSAA = false;
        presenter._camera.allowDynamicResolution = false;
        presenter._camera.targetDisplay = 0;
        presenter._uiFrame = uiFrame;
        return presenter;
    }

    public void Prepare(RenderTexture source, int frame)
    {
        if (_prepared != _validated) throw new InvalidOperationException("Previous presentation frame was not validated.");
        _source = source;
        _prepared = frame;
        _presenter.Arm(source, frame);
        _camera.enabled = true;
    }

    private void ObserveSubmitted(RenderTexture destination)
    {
        RenderTexture previous = RenderTexture.active;
        bool previousSrgb = GL.sRGBWrite;
        try
        {
            if (_prepared != Time.frameCount || _rendered == _prepared || _uiFrame() != _prepared || _beforePresentationFrame != _prepared)
                throw new InvalidOperationException("Presentation must run once after same-frame UI.");
            if (_camera.targetTexture != null)
                throw new NotSupportedException("Presentation gate requires a backbuffer-bound camera.");
            int width = _camera.pixelWidth, height = _camera.pixelHeight;
            if (width < 32 || height < 32 || width != Screen.width || height != Screen.height)
                throw new NotSupportedException($"Unexpected backbuffer dimensions: camera={width}x{height}, screen={Screen.width}x{Screen.height}");
            if (_reference == null || _reference.width != width || _reference.height != height)
            {
                ReleaseReference();
                _reference = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                if (!_reference.Create()) throw new InvalidOperationException("Presentation reference allocation failed.");
            }
            // Explicit linear-to-sRGB conversion in Linear projects; HDR values clip
            // to LDR here. This is a copy fixture, not production tone mapping.
            GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.Blit(_source, _reference);
            _actual = Read(destination, width, height);
            _rendered = _prepared;
        }
        catch (Exception exception) { _failure = exception; }
        finally { GL.sRGBWrite = previousSrgb; RenderTexture.active = previous; }
    }

    public void Validate()
    {
        if (_failure != null) throw new InvalidOperationException("Backbuffer presentation failed.", _failure);
        if (_rendered != _prepared || _actual == null) throw new InvalidOperationException("Missing backbuffer presentation callback.");
        Color32[] expected = Read(_reference, _reference.width, _reference.height);
        int coloured = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            Color32 a = _actual[i], e = expected[i];
            // Backbuffer alpha is platform-owned. Check all RGB pixels only.
            if (Math.Abs(a.r - e.r) > 3 || Math.Abs(a.g - e.g) > 3 || Math.Abs(a.b - e.b) > 3)
                throw new InvalidOperationException($"Backbuffer RGB mismatch: frame={_prepared}, xy={i % _reference.width},{i / _reference.width}, expected={e}, actual={a}");
            if (e.r > 20 && e.r > 3 * e.g && e.r > 3 * e.b) coloured++;
        }
        if (coloured == 0) throw new InvalidOperationException("Backbuffer reference lost red fixture.");
        _validated = _prepared;
        Debug.Log($"Backbuffer presentation PASSED: frame={_prepared}, source={_source.width}x{_source.height}, display={_reference.width}x{_reference.height}, colourSpace={QualitySettings.activeColorSpace}, all RGB pixels checked.");
        _actual = null;
    }

    private static Color32[] Read(RenderTexture target, int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
        RenderTexture previous = RenderTexture.active;
        try { RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, width, height), 0, 0); texture.Apply(); return texture.GetPixels32(); }
        finally { RenderTexture.active = previous; DestroyImmediate(texture); }
    }

    private void ReleaseReference()
    {
        if (_reference != null) { _reference.Release(); DestroyImmediate(_reference); _reference = null; }
    }

    public void Dispose()
    {
        if (_camera != null) _camera.enabled = false;
        _source = null; _actual = null;
        ReleaseReference();
        DestroyImmediate(gameObject);
    }
}
