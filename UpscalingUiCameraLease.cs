#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Routes isolated screen-camera UI after scene reconstruction, without
    /// changing canvas render mode, materials, hierarchy or plane distance. A vacant
    /// unnamed layer is leased and every changed object's original layer restored.</summary>
    public sealed class UpscalingUiCameraLease : IDisposable
    {
        private readonly Camera _scene;
        private readonly List<Canvas> _canvases = new List<Canvas>();
        private readonly int _originalMask, _mask;
        private readonly int _layer;
        private readonly Dictionary<GameObject, int> _layers = new Dictionary<GameObject, int>();
        private bool _disposed;
        public Camera Camera { get; private set; }
        public UpscalingUiCameraLease(Camera scene, Canvas[] canvases)
        {
            if (scene == null || canvases == null) throw new ArgumentNullException();
            _scene = scene; _originalMask = scene.cullingMask;
            foreach (var canvas in canvases)
            {
                if (canvas == null || !canvas.isActiveAndEnabled || !canvas.isRootCanvas ||
                    canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.worldCamera != scene) continue;
                _canvases.Add(canvas);
            }
            if (_canvases.Count == 0) return;
            int used = 0;
            foreach (var transform in Resources.FindObjectsOfTypeAll<Transform>())
                if (transform.gameObject.scene.IsValid()) used |= 1 << transform.gameObject.layer;
            _layer = -1;
            for (int index = 31; index >= 8; index--)
                if ((used & (1 << index)) == 0 && string.IsNullOrEmpty(LayerMask.LayerToName(index))) { _layer = index; break; }
            if (_layer < 0) throw new NotSupportedException("No unused unnamed layer available for full-resolution UI.");
            _mask = 1 << _layer;
            ValidateIsolation(); // No mutations until exclusive UI layer ownership is proven.
            var owner = new GameObject("Optikist full-resolution UI") { hideFlags = HideFlags.HideAndDontSave };
            Camera = owner.AddComponent<Camera>(); Camera.enabled = false;
            try
            {
                Refresh();
                foreach (var canvas in _canvases) canvas.worldCamera = Camera;
                scene.cullingMask = _originalMask & ~_mask;
            }
            catch { Dispose(); throw; }
        }
        private bool Owns(Transform transform)
        {
            foreach (var canvas in _canvases)
                if (canvas != null && (transform == canvas.transform || transform.IsChildOf(canvas.transform))) return true;
            return false;
        }
        private void ValidateIsolation()
        {
            foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if ((_mask & (1 << renderer.gameObject.layer)) != 0)
                    throw new NotSupportedException("UI layer also contains scene geometry: " + renderer.name);
            foreach (var renderer in UnityEngine.Object.FindObjectsOfType<CanvasRenderer>())
                if ((_mask & (1 << renderer.gameObject.layer)) != 0 && !Owns(renderer.transform))
                    throw new NotSupportedException("UI layer is shared with an unrelated canvas: " + renderer.name);
            foreach (var canvas in _canvases)
            {
                if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.targetDisplay != 0 ||
                    (canvas.worldCamera != _scene && canvas.worldCamera != Camera))
                    throw new NotSupportedException("Screen UI ownership changed; restore before reacquiring.");
                if (canvas.GetComponentsInChildren<Collider>(true).Length != 0 ||
                    canvas.GetComponentsInChildren<Collider2D>(true).Length != 0 ||
                    canvas.GetComponentsInChildren<Renderer>(true).Length != 0)
                    throw new NotSupportedException("Screen UI subtree contains physics or scene geometry; layer routing refused.");
                foreach (var child in canvas.GetComponentsInChildren<Canvas>(true))
                    if (child != canvas && child.renderMode == RenderMode.WorldSpace)
                        throw new NotSupportedException("Screen UI subtree contains world-space UI.");
            }
        }
        public void Refresh()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingUiCameraLease));
            if (Camera == null) return;
            ValidateIsolation();
            float next = float.PositiveInfinity;
            foreach (var other in UnityEngine.Camera.allCameras)
            {
                if (other == _scene || other == Camera || other.gameObject.name == "Optikist FSR presentation" || other.targetTexture != null) continue;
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
