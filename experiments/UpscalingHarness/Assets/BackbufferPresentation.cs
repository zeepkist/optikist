using System;
using UnityEngine;
using ZeepCentraal.Optikist;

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

    public static BackbufferPresentation Create(Camera ui, Func<int> uiFrame)
    {
        BackbufferPresentation presenter = null;
        var common = Fsr31GameplayPresenter.Create(ui, frame => { },
            error => presenter._failure = error,
            () => presenter._beforePresentationFrame = Time.frameCount);
        presenter = common.gameObject.AddComponent<BackbufferPresentation>();
        presenter._presenter = common;
        common.Submitted += presenter.ObserveSubmitted;
        presenter._camera = common.GetComponent<Camera>();
        presenter._camera.enabled = false;
        presenter._camera.depth = ui.depth + 1;
        presenter._camera.cullingMask = 0;
        presenter._camera.clearFlags = CameraClearFlags.Nothing;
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
