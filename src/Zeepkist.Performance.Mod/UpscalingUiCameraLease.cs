#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist
{
    // Full-resolution screen UI uses a separate depth-only camera and an unused
    // unnamed layer. Restore every changed object; never change physics layers.
    public sealed class UpscalingUiCameraLease : IDisposable
    {
        private readonly Camera _scene;
        private readonly List<Canvas> _canvases = new List<Canvas>();
        private readonly Dictionary<GameObject, int> _layers = new Dictionary<GameObject, int>();
        private readonly HashSet<GameObject> _owned = new HashSet<GameObject>();
        private readonly List<GameObject> _released = new List<GameObject>();
        private readonly List<Canvas> _childCanvases = new List<Canvas>();
        private readonly List<CanvasRenderer> _renderers = new List<CanvasRenderer>();
        private readonly List<Scene> _isolationScenes = new List<Scene>();
        private readonly List<GameObject> _roots = new List<GameObject>();
        private readonly List<Renderer> _sceneRenderers = new List<Renderer>();
        private readonly List<CanvasRenderer> _sceneCanvasRenderers = new List<CanvasRenderer>();
        public long LastIsolationTicks { get; private set; }
        public long LastHierarchyTicks { get; private set; }
        private static readonly Type Collider2DType = Type.GetType("UnityEngine.Collider2D, UnityEngine.Physics2DModule", false);
        private readonly int _originalMask, _mask, _layer;
        private bool _disposed;
        public int ConfigurationCopies { get; private set; }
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
                if (transform.gameObject.scene.IsValid())
                {
                    used |= 1 << transform.gameObject.layer;
                    // Includes DontDestroyOnLoad, absent from SceneManager's list.
                    var loadedScene = transform.gameObject.scene;
                    if (!_isolationScenes.Contains(loadedScene)) _isolationScenes.Add(loadedScene);
                }
            _layer = -1;
            for (int index = 31; index >= 8; index--)
                if ((used & (1 << index)) == 0 && string.IsNullOrEmpty(LayerMask.LayerToName(index))) { _layer = index; break; }
            if (_layer < 0) throw new NotSupportedException("No unused unnamed layer available for full-resolution UI.");
            _mask = 1 << _layer;
            var owner = new GameObject("Optikist full-resolution UI") { hideFlags = HideFlags.HideAndDontSave };
            Camera = owner.AddComponent<Camera>(); Camera.enabled = false;
            try { Refresh(); scene.cullingMask = _originalMask & ~_mask; }
            catch { Dispose(); throw; }
        }
        private void ValidateIsolation()
        {
            // Unsorted, reusable native hierarchy queries: no renderer arrays or
            // catalog scan each frame. Re-enumerate roots/components, not a stale
            // renderer cache, so newly spawned/inactive/reparented objects count.
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!_isolationScenes.Contains(scene)) _isolationScenes.Add(scene);
            }
            for (int i = _isolationScenes.Count - 1; i >= 0; i--)
            {
                var scene = _isolationScenes[i];
                if (!scene.IsValid() || !scene.isLoaded) { _isolationScenes.RemoveAt(i); continue; }
                if (_roots.Capacity <= scene.rootCount) _roots.Capacity = scene.rootCount + 1;
                scene.GetRootGameObjects(_roots);
                foreach (var root in _roots)
                {
                    root.GetComponentsInChildren(true, _sceneRenderers);
                    foreach (var renderer in _sceneRenderers) ValidateRenderer(renderer);
                    root.GetComponentsInChildren(true, _sceneCanvasRenderers);
                    foreach (var renderer in _sceneCanvasRenderers) ValidateRenderer(renderer);
                }
            }
        }
        private void ValidateRenderer(Component renderer)
        {
            var owner = renderer.gameObject;
            if (owner.layer == _layer && owner.scene.IsValid() && !_owned.Contains(owner))
                throw new NotSupportedException("Another renderer acquired the leased UI layer: " + renderer.name);
        }
        private void GatherOwned()
        {
            // Rebuild every refresh: inactive, newly spawned and reparented UI
            // remain covered. Enumerate UI components directly, not each model's
            // transforms followed by repeated component and ancestry searches.
            _owned.Clear();
            foreach (var canvas in _canvases)
            {
                if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.targetDisplay != 0 ||
                    (canvas.worldCamera != _scene && canvas.worldCamera != Camera))
                    throw new NotSupportedException("Screen UI ownership changed; restore before reacquiring.");
                canvas.GetComponentsInChildren(true, _childCanvases);
                foreach (var child in _childCanvases)
                {
                    if (child != canvas && child.renderMode == RenderMode.WorldSpace)
                        throw new NotSupportedException("Screen UI subtree contains world-space UI.");
                    _owned.Add(child.gameObject);
                }
                canvas.GetComponentsInChildren(true, _renderers);
                foreach (var renderer in _renderers) _owned.Add(renderer.gameObject);
            }
            foreach (var owner in _owned)
                if (owner.GetComponent<Collider>() != null ||
                    (Collider2DType != null && owner.GetComponent(Collider2DType) != null) || owner.GetComponent<Renderer>() != null)
                    throw new NotSupportedException("UI object itself shares physics or scene geometry: " + owner.name + "; separate component routing required.");
        }
        public void Refresh(Camera presenter = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingUiCameraLease));
            if (Camera == null) return;
            // A pooled/reparented UI element no longer belongs to this lease.
            // Return its original layer before allowing it to leave the UI camera.
            long phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
            GatherOwned();
            _released.Clear();
            foreach (var entry in _layers)
                if (entry.Key == null || !_owned.Contains(entry.Key))
                {
                    if (entry.Key != null && entry.Key.layer == _layer) entry.Key.layer = entry.Value;
                    _released.Add(entry.Key);
                }
            foreach (var owner in _released) _layers.Remove(owner);
            LastHierarchyTicks = System.Diagnostics.Stopwatch.GetTimestamp() - phaseStart;
            phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
            ValidateIsolation();
            LastIsolationTicks = System.Diagnostics.Stopwatch.GetTimestamp() - phaseStart;
            float next = float.PositiveInfinity;
            foreach (var other in UnityEngine.Camera.allCameras)
            {
                if (other == _scene || other == Camera || other == presenter || other.targetTexture != null) continue;
                if (other.depth == _scene.depth) throw new NotSupportedException("Ambiguous UI camera ordering.");
                if (other.depth > _scene.depth) next = Mathf.Min(next, other.depth);
            }
            float depth = float.IsPositiveInfinity(next) ? _scene.depth + 2 : _scene.depth + (next - _scene.depth) * .5f;
            if (!(depth > _scene.depth && depth < next)) throw new NotSupportedException("No full-resolution UI camera depth available.");
            if (ConfigurationCopies == 0)
            {
                Camera.CopyFrom(_scene); ConfigurationCopies++;
                // Never temporarily switch the live UI camera back to deferred
                // every frame. Static render configuration belongs to this lease.
                Camera.renderingPath = RenderingPath.Forward;
                Camera.rect = new Rect(0, 0, 1, 1);
                Camera.clearFlags = CameraClearFlags.Depth; Camera.cullingMask = _mask;
                Camera.depthTextureMode = DepthTextureMode.None;
                Camera.allowHDR = false; Camera.allowMSAA = false; Camera.allowDynamicResolution = false;
            }
            if (Camera.renderingPath != RenderingPath.Forward || Camera.clearFlags != CameraClearFlags.Depth ||
                Camera.cullingMask != _mask || Camera.depthTextureMode != DepthTextureMode.None ||
                Camera.allowHDR || Camera.allowMSAA || Camera.allowDynamicResolution)
                throw new NotSupportedException("Owned UI camera rendering configuration changed.");
            // Pose/lens follow the scene, but unchanged setters must not dirty UI.
            if (Camera.transform.position != _scene.transform.position || Camera.transform.rotation != _scene.transform.rotation)
                Camera.transform.SetPositionAndRotation(_scene.transform.position, _scene.transform.rotation);
            if (Camera.fieldOfView != _scene.fieldOfView) Camera.fieldOfView = _scene.fieldOfView;
            if (Camera.orthographic != _scene.orthographic) Camera.orthographic = _scene.orthographic;
            if (Camera.orthographicSize != _scene.orthographicSize) Camera.orthographicSize = _scene.orthographicSize;
            if (Camera.nearClipPlane != _scene.nearClipPlane) Camera.nearClipPlane = _scene.nearClipPlane;
            if (Camera.farClipPlane != _scene.farClipPlane) Camera.farClipPlane = _scene.farClipPlane;
            if (Camera.aspect != _scene.aspect) Camera.aspect = _scene.aspect;
            if (Camera.targetTexture != null) Camera.targetTexture = null;
            if (Camera.projectionMatrix != _scene.projectionMatrix) Camera.projectionMatrix = _scene.projectionMatrix;
            if (Camera.depth != depth) Camera.depth = depth;
            foreach (var owner in _owned)
            {
                    if (!_layers.ContainsKey(owner)) _layers.Add(owner, owner.layer);
                    else if (owner.layer != _layer) throw new NotSupportedException("Another component changed a leased UI layer.");
                    if (owner.layer != _layer) owner.layer = _layer;
            }
            // Reassigning an unchanged Canvas camera can dirty UI every frame.
            foreach (var canvas in _canvases)
                if (canvas.worldCamera != Camera) canvas.worldCamera = Camera;
            if (!Camera.enabled) Camera.enabled = true;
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
