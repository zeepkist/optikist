using System;
using System.Collections.Generic;
using UnityEngine;

// Harness only. Both scene and UI use the normal enabled-camera loop.
public sealed class LoopUiComposition : MonoBehaviour, IDisposable
{
    private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
    private Camera _camera;
    private RenderTexture _before, _composed;
    private Color[] _expected;
    private int _prepared = -1, _copied = -1, _culled = -1, _rendered = -1, _validated = -1;
    private Exception _failure;
    private BackbufferPresentation _presenter;
    public bool ExplicitSubmission;

    public void EnablePresentation(Action beforePresentation = null)
    {
        if (_presenter != null) throw new InvalidOperationException("Presentation already configured.");
        _presenter = BackbufferPresentation.Create(_camera, () => _rendered, beforePresentation);
    }

    public static LoopUiComposition Create(Camera scene,
        Func<Camera, List<UnityEngine.Object>, Color[]> createUi)
    {
        var owner = new GameObject("Normal-loop full-resolution UI");
        var instance = owner.AddComponent<LoopUiComposition>();
        try
        {
            instance._camera = owner.AddComponent<Camera>();
            Camera camera = instance._camera;
            camera.enabled = false;
            camera.depth = scene.depth + 1;
            camera.cullingMask = 1 << 5;
            camera.clearFlags = CameraClearFlags.Depth;
            camera.orthographic = true;
            camera.orthographicSize = 2;
            camera.nearClipPlane = .1f; camera.farClipPlane = 20;
            camera.allowHDR = true; camera.allowMSAA = false;
            camera.allowDynamicResolution = false;
            camera.renderingPath = RenderingPath.Forward;
            instance._expected = createUi(camera, instance._owned);
            if (instance._expected.Length != 256) throw new InvalidOperationException("Expected 16x16 UI checker.");
            return instance;
        }
        catch { instance.Dispose(); throw; }
    }

    public void Prepare(int width, int height, int frame)
    {
        if (_prepared != _validated) throw new InvalidOperationException("Previous UI frame was not validated.");
        if (_composed == null || _composed.width != width || _composed.height != height)
        {
            ReleaseTargets();
            _before = Target(width, height);
            _composed = Target(width, height);
            _camera.targetTexture = _composed;
            _camera.aspect = (float)width / height;
        }
        _prepared = frame;
        _camera.enabled = !ExplicitSubmission;
        Canvas.ForceUpdateCanvases();
        if (_presenter != null) _presenter.Prepare(_composed, frame);
    }

    public void CopyScene(RenderTexture output)
    {
        try
        {
            if (_prepared != Time.frameCount || _copied == _prepared || _culled == _prepared)
                throw new InvalidOperationException("Scene/UI submission order failed.");
            if (output == null || output.width != _composed.width || output.height != _composed.height)
                throw new InvalidOperationException("UI must receive full-resolution post-processed output.");
            Graphics.Blit(output, _before);
            Graphics.Blit(output, _composed);
            _copied = _prepared;
            if (ExplicitSubmission)
            {
                _camera.enabled = true;
                try { _camera.Render(); }
                finally { _camera.enabled = false; }
            }
        }
        catch (Exception exception) { _failure = exception; }
    }

    private void OnPreCull()
    {
        if (_copied != Time.frameCount || _culled == Time.frameCount)
            _failure = new InvalidOperationException("UI culled before scene submission or more than once.");
        _culled = Time.frameCount;
    }

    private void OnPostRender()
    {
        if (_culled != Time.frameCount || _rendered == Time.frameCount)
            _failure = new InvalidOperationException("Unexpected UI render callback.");
        _rendered = Time.frameCount;
    }

    public void Validate()
    {
        if (_failure != null) throw new InvalidOperationException("Normal-loop UI failed.", _failure);
        if (_rendered != _prepared || _copied != _prepared)
            throw new InvalidOperationException("Missing UI render or scene submission.");
        Color[] before = Read(_before), after = Read(_composed);
        int changed = 0;
        for (int y = 0; y < _composed.height; y++) for (int x = 0; x < _composed.width; x++)
        {
            int index = y * _composed.width + x;
            bool inside = x >= 8 && x < 24 && y >= 8 && y < 24;
            Color expected = inside ? _expected[(y - 8) * 16 + x - 8] : before[index];
            bool pixelChanged = false;
            for (int c = 0; c < 4; c++)
            {
                float actual = after[index][c];
                if (float.IsNaN(actual) || float.IsInfinity(actual) ||
                    float.IsNaN(before[index][c]) || float.IsInfinity(before[index][c]))
                    throw new InvalidOperationException("Nonfinite UI output/reference.");
                // RGB for checker; all RGBA channels outside, matching spatial gate.
                if ((!inside || c < 3) && Mathf.Abs(actual - expected[c]) > .015f)
                    throw new InvalidOperationException($"Loop UI pixel failed: frame={_prepared}, xy={x},{y}, channel={c}, inside={inside}, expected={expected[c]}, actual={actual}");
                pixelChanged |= Mathf.Abs(actual - before[index][c]) > .015f;
            }
            if (inside && pixelChanged) changed++;
        }
        if (changed == 0) throw new InvalidOperationException("UI produced no changed pixels.");
        if (_presenter != null) _presenter.Validate();
        _validated = _prepared;
        Debug.Log($"Normal-loop UI frame PASSED: frame={_prepared}, output={_composed.width}x{_composed.height}, 256 checker pixels and outside RGBA preserved.");
    }

    private static RenderTexture Target(int width, int height)
    {
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        if (!target.Create()) { DestroyImmediate(target); throw new InvalidOperationException("UI target allocation failed."); }
        return target;
    }

    private static Color[] Read(RenderTexture target)
    {
        var texture = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true);
        RenderTexture previous = RenderTexture.active;
        try { RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply(); return texture.GetPixels(); }
        finally { RenderTexture.active = previous; DestroyImmediate(texture); }
    }

    private void ReleaseTargets()
    {
        if (_camera != null) { _camera.enabled = false; _camera.targetTexture = null; }
        foreach (var target in new[] { _before, _composed })
            if (target != null) { target.Release(); DestroyImmediate(target); }
        _before = _composed = null;
    }

    public void Dispose()
    {
        if (_presenter != null) { _presenter.Dispose(); _presenter = null; }
        ReleaseTargets();
        for (int i = _owned.Count - 1; i >= 0; i--) if (_owned[i] != null) DestroyImmediate(_owned[i]);
        _owned.Clear();
        if (gameObject != null) DestroyImmediate(gameObject);
    }
}
