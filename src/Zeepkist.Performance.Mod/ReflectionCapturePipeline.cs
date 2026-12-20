using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

internal sealed class ReflectionCapturePipeline
{
    private static readonly List<ReflectionCapturePipeline> Retired = new List<ReflectionCapturePipeline>();
    private readonly ReflectionProbe _display;
    private readonly ReflectionProbe _capture;
    private readonly GameObject _owner;
    private readonly ReflectionProbeMode _originalMode;
    private readonly Texture _originalCustomTexture;
    private readonly bool _originalBoxProjection;
    private Vector3 _originalSize;
    private readonly Vector3 _originalCenter;
    private readonly Vector3 _originalPosition;
    private readonly RenderTexture[] _textures = new RenderTexture[2];
    private readonly ReflectionPublication _publication = new ReflectionPublication();
    private int _renderId = -1;
    private bool _retired, _discardPending;

    // Keep the current front and let Unity finish the old back before reusing it.
    public void Invalidate() => _discardPending = Pending;
    public bool Pending => _publication.Pending;
    public double LastLatencyMs => _publication.LatencyMs;
    public bool Aborted { get; private set; }

    public ReflectionCapturePipeline(ReflectionProbe display)
    {
        _display = display; _originalMode = display.mode; _originalCustomTexture = display.customBakedTexture;
        _originalBoxProjection = display.boxProjection; _originalSize = display.size; _originalCenter = display.center;
        _originalPosition = display.transform.position;
        _owner = new GameObject("Optikist Reflection Capture") { hideFlags = HideFlags.HideAndDontSave };
        _capture = null!;
        try
        {
            _capture = _owner.AddComponent<ReflectionProbe>();
            _capture.mode = ReflectionProbeMode.Realtime;
            _capture.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _capture.size = Vector3.zero; // Capture worker contributes no reflection volume.
            RenderTextureFormat format = display.hdr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            if (!SystemInfo.SupportsRenderTextureFormat(format)) throw new NotSupportedException("Reflection render texture format unavailable.");
            for (int index = 0; index < _textures.Length; index++)
            {
                _textures[index] = new RenderTexture(display.resolution, display.resolution, 16, format)
                {
                    name = "Optikist Reflection Buffer", hideFlags = HideFlags.HideAndDontSave,
                    dimension = TextureDimension.Cube, useMipMap = true, autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                };
                if (!_textures[index].Create()) throw new InvalidOperationException("Reflection buffer creation failed.");
            }
        }
        catch { Destroy(); throw; }
    }

    public bool Matches(ReflectionProbe display) => ReferenceEquals(display, _display) && _textures[0].width == display.resolution &&
        _textures[0].format == (display.hdr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32);

    // V18 SetToSkybox changes influence size. Restore that latest vanilla value, not old room bounds.
    public void ObserveVanillaSize(Vector3 size) => _originalSize = size;

    public bool Poll(double now)
    {
        if (!Pending) return false;
        if (_capture == null)
        {
            _publication.Cancel(); Aborted = true;
            Retire(); return false;
        }
        if (!_capture.IsFinishedRendering(_renderId)) return false;
        if (_discardPending)
        {
            _discardPending = false;
            _publication.Cancel();
            return false;
        }
        if (!_publication.Complete(true, now)) return false;
        if (!_retired && _display != null)
        {
            _display.customBakedTexture = _textures[_publication.Front];
            _display.transform.position = new Vector3(_publication.X, _publication.Y, _publication.Z);
            if (ReflectionVolumeApi.TryGet(_display.transform.position, out Bounds room))
            {
                _display.size = room.size; _display.center = room.center - _display.transform.position;
                _display.boxProjection = true;
            }
            else
            {
                _display.size = _originalSize; _display.center = _originalCenter;
                _display.boxProjection = _originalBoxProjection;
            }
            _display.mode = ReflectionProbeMode.Custom;
        }
        return true;
    }

    public void Begin(Vector3 origin, ReflectionProbeTimeSlicingMode slicing, double now)
    {
        if (Pending || _retired) return;
        _capture.transform.position = origin;
        _capture.cullingMask = _display.cullingMask;
        _capture.clearFlags = _display.clearFlags;
        _capture.backgroundColor = _display.backgroundColor;
        _capture.nearClipPlane = _display.nearClipPlane;
        _capture.farClipPlane = _display.farClipPlane;
        _capture.shadowDistance = _display.shadowDistance;
        _capture.hdr = _display.hdr;
        _capture.resolution = _display.resolution;
        _capture.timeSlicingMode = slicing;
        _renderId = _capture.RenderProbe(_textures[_publication.Back]);
        if (_renderId < 0) throw new InvalidOperationException("Reflection capture request failed.");
        _publication.Begin(origin.x, origin.y, origin.z, now);
    }

    public void Retire()
    {
        if (_retired) return;
        _retired = true;
        if (_display != null)
        {
            _display.mode = _originalMode;
            _display.customBakedTexture = _originalCustomTexture;
            _display.size = _originalSize; _display.center = _originalCenter; _display.boxProjection = _originalBoxProjection;
            _display.transform.position = _originalPosition;
        }
        if (Pending) Retired.Add(this); else Destroy();
    }

    public static void PollRetired()
    {
        for (int index = Retired.Count - 1; index >= 0; index--)
        {
            var pipeline = Retired[index]; pipeline.Poll(Time.realtimeSinceStartup);
            if (pipeline.Pending) continue;
            pipeline.Destroy(); Retired.RemoveAt(index);
        }
    }

    public static void Shutdown()
    {
        // The normal render callback is detached on disable. Keep polling only unfinished work.
        PollRetired();
        if (Retired.Count == 0 || _cleanup != null) return;
        var owner = new GameObject("Optikist Reflection Cleanup") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(owner);
        _cleanup = owner.AddComponent<ReflectionCleanup>();
    }

    private static ReflectionCleanup? _cleanup;

    internal static bool Drain()
    {
        PollRetired();
        if (Retired.Count != 0) return false;
        _cleanup = null;
        return true;
    }

    private void Destroy()
    {
        if (_owner != null) UnityEngine.Object.Destroy(_owner);
        foreach (RenderTexture texture in _textures)
            if (texture != null) UnityEngine.Object.Destroy(texture);
    }
}

internal sealed class ReflectionCleanup : MonoBehaviour
{
    private void Update()
    {
        if (ReflectionCapturePipeline.Drain()) Destroy(gameObject);
    }
}
