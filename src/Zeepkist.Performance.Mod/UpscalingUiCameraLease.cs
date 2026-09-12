#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Full-resolution screen UI uses a separate depth-only camera and an unused
    // unnamed layer. Restore every changed object; never change physics layers.
    public sealed class UpscalingUiCameraLease : IDisposable
    {
        private readonly Camera _scene;
        private readonly List<Canvas> _canvases = new List<Canvas>();
        private readonly Dictionary<GameObject, int> _layers = new Dictionary<GameObject, int>();
        private static readonly Type Collider2DType = Type.GetType("UnityEngine.Collider2D, UnityEngine.Physics2DModule", false);
        private readonly int _originalMask, _mask, _layer;
        private bool _disposed;
        public Camera Camera { get; private set; }
        public UpscalingUiCameraLease(Camera scene, Canvas[] canvases)
        {
            if (scene == null || canvases == null) throw new ArgumentNullException();
            _scene = scene; _originalMask = scene.cullingMask;
            foreach (var canvas in canvases)
                if (canvas != null && canvas.isActiveAndEnabled && canvas.isRootCanvas &&
                    canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera == scene) _canvases.Add(canvas);
            if (_canvases.Count == 0) return;
            int used = 0;
            foreach (var transform in Resources.FindObjectsOfTypeAll<Transform>())
                if (transform.gameObject.scene.IsValid()) used |= 1 << transform.gameObject.layer;
            _layer = -1;
            for (int index = 31; index >= 8; index--)
                if ((used & (1 << index)) == 0 && string.IsNullOrEmpty(LayerMask.LayerToName(index))) { _layer = index; break; }
            if (_layer < 0) throw new NotSupportedException("No unused unnamed layer available for full-resolution UI.");
            _mask = 1 << _layer;
            ValidateIsolation();
            var owner = new GameObject("Optikist full-resolution UI") { hideFlags = HideFlags.HideAndDontSave };
            Camera = owner.AddComponent<Camera>(); Camera.enabled = false;
            try { Refresh(); scene.cullingMask = _originalMask & ~_mask; }
            catch { Dispose(); throw; }
        }
        private bool Owns(Transform transform)
        {
            // Preview models/physics can share this hierarchy. Only Unity UI
            // objects are moved; never infer render ownership from parentage alone.
            if (transform.GetComponent<Canvas>() == null && transform.GetComponent<CanvasRenderer>() == null) return false;
            foreach (var canvas in _canvases)
                if (canvas != null && (transform == canvas.transform || transform.IsChildOf(canvas.transform))) return true;
            return false;
        }
        private void ValidateIsolation()
        {
            foreach (var transform in Resources.FindObjectsOfTypeAll<Transform>())
                if (transform.gameObject.scene.IsValid() && transform.gameObject.layer == _layer && !Owns(transform))
                    throw new NotSupportedException("Another object acquired the leased UI layer: " + transform.name);
            foreach (var canvas in _canvases)
            {
                if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.targetDisplay != 0 ||
                    (canvas.worldCamera != _scene && canvas.worldCamera != Camera))
                    throw new NotSupportedException("Screen UI ownership changed; restore before reacquiring.");
                foreach (var transform in canvas.GetComponentsInChildren<Transform>(true))
                {
                    if (!Owns(transform)) continue;
                    if (transform.GetComponent<Collider>() != null ||
                        (Collider2DType != null && transform.GetComponent(Collider2DType) != null) || transform.GetComponent<Renderer>() != null)
                        throw new NotSupportedException("UI object itself shares physics or scene geometry: " + transform.name + "; separate component routing required.");
                }
                foreach (var child in canvas.GetComponentsInChildren<Canvas>(true))
                    if (child != canvas && child.renderMode == RenderMode.WorldSpace)
                        throw new NotSupportedException("Screen UI subtree contains world-space UI.");
            }
        }
        public void Refresh(Camera presenter = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingUiCameraLease));
            if (Camera == null) return;
            // A pooled/reparented UI element no longer belongs to this lease.
            // Return its original layer before allowing it to leave the UI camera.
            var released = new List<GameObject>();
            foreach (var entry in _layers)
                if (entry.Key == null || !Owns(entry.Key.transform))
                {
                    if (entry.Key != null && entry.Key.layer == _layer) entry.Key.layer = entry.Value;
                    released.Add(entry.Key);
                }
            foreach (var owner in released) _layers.Remove(owner);
            ValidateIsolation();
            float next = float.PositiveInfinity;
            foreach (var other in UnityEngine.Camera.allCameras)
            {
                if (other == _scene || other == Camera || other == presenter || other.targetTexture != null) continue;
                if (other.depth == _scene.depth) throw new NotSupportedException("Ambiguous UI camera ordering.");
                if (other.depth > _scene.depth) next = Mathf.Min(next, other.depth);
            }
            float depth = float.IsPositiveInfinity(next) ? _scene.depth + 2 : _scene.depth + (next - _scene.depth) * .5f;
            if (!(depth > _scene.depth && depth < next)) throw new NotSupportedException("No full-resolution UI camera depth available.");
            Camera.CopyFrom(_scene);
            Camera.transform.SetPositionAndRotation(_scene.transform.position, _scene.transform.rotation);
            Camera.targetTexture = null; Camera.rect = new Rect(0, 0, 1, 1);
            Camera.clearFlags = CameraClearFlags.Depth; Camera.cullingMask = _mask;
            Camera.depth = depth; Camera.depthTextureMode = DepthTextureMode.None;
            Camera.allowHDR = false; Camera.allowMSAA = false; Camera.allowDynamicResolution = false;
            foreach (var canvas in _canvases)
            {
                foreach (var transform in canvas.GetComponentsInChildren<Transform>(true))
                {
                    if (!Owns(transform)) continue;
                    var owner = transform.gameObject;
                    if (!_layers.ContainsKey(owner)) _layers.Add(owner, owner.layer);
                    else if (owner.layer != _layer) throw new NotSupportedException("Another component changed a leased UI layer.");
                    owner.layer = _layer;
                }
                canvas.worldCamera = Camera;
            }
            Camera.enabled = true;
        }
        public void Dispose()
        {
            if (_disposed) return;
            if (Camera != null) Camera.enabled = false;
            foreach (var canvas in _canvases)
                if (canvas != null && canvas.worldCamera == Camera) canvas.worldCamera = _scene;
            if (_scene != null) _scene.cullingMask = (_scene.cullingMask & ~_mask) | (_originalMask & _mask);
            foreach (var entry in _layers)
                if (entry.Key != null && entry.Key.layer == _layer) entry.Key.layer = entry.Value;
            if (Camera != null) UnityEngine.Object.Destroy(Camera.gameObject);
            _disposed = true;
        }
    }
}
