#nullable disable
using System;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Preserve the game's sky -> depth-only scene composition in one target.
    // Early binding precedes native camera scheduling; jitter waits for LateUpdate.
    public sealed class UpscalingSkyCameraLease : IDisposable
    {
        private readonly Camera _scene, _sky;
        private readonly bool _automaticProjection;
        private RenderTexture _target;
        private float _aspect;
        private bool _msaa, _jitterApplied;
        private Matrix4x4 _projection, _nonJittered;
        private Vector2 _jitter;
        private int _renderedFrame = -1;
        public Exception Failure { get; private set; }
        // Candidates must come from explicit game references, never camera names
        // or a guess based on render order. Duplicate references are harmless.
        public static Camera SelectBoundCamera(Camera scene, System.Collections.Generic.IEnumerable<Camera> candidates)
        {
            Camera selected = null;
            foreach (var candidate in candidates)
            {
                if (candidate == null || candidate == scene || !candidate.isActiveAndEnabled) continue;
                if (selected != null && selected != candidate)
                    throw new NotSupportedException("Multiple active sky camera bindings precede gameplay.");
                selected = candidate;
            }
            if (selected == null) throw new NotSupportedException("Depth-only gameplay has no active bound sky camera; refusing stale colour history.");
            return selected;
        }
        public UpscalingSkyCameraLease(Camera scene, Camera sky, bool automaticProjection = true)
        {
            _scene = scene; _sky = sky; _automaticProjection = automaticProjection;
            Validate(); Camera.onPreCull += BeforeCull; Camera.onPostRender += AfterRender;
        }
        private void Validate()
        {
            if (_scene == null || _sky == null || !_sky.isActiveAndEnabled || _sky == _scene ||
                _sky.targetTexture != _target || _sky.targetDisplay != _scene.targetDisplay ||
                _sky.rect != _scene.rect || _sky.stereoEnabled || _sky.depth >= _scene.depth ||
                (_sky.clearFlags != CameraClearFlags.Skybox && _sky.clearFlags != CameraClearFlags.Color))
                throw new NotSupportedException("Paired sky camera does not clear the scene background before gameplay.");
        }
        public void Prepare(RenderTexture target, Vector2 jitter)
        {
            Restore(); Validate();
            if (target == null || !target.IsCreated() || target.antiAliasing != 1 || target.depth < 16)
                throw new ArgumentException("Sky and scene require a shared single-sample colour/depth target.");
            _aspect = _sky.aspect; _msaa = _sky.allowMSAA; _jitter = jitter; _renderedFrame = -1;
            _sky.aspect = _aspect; _sky.allowMSAA = false;
            _target = target; _sky.targetTexture = target;
        }
        private void BeforeCull(Camera camera)
        {
            if (camera != _sky || _target == null) return;
            try
            {
            Validate();
            _projection = _sky.projectionMatrix; _nonJittered = _sky.nonJitteredProjectionMatrix;
            _sky.nonJitteredProjectionMatrix = _projection;
            _sky.projectionMatrix = Matrix4x4.Translate(new Vector3(2 * _jitter.x / _target.width,
                2 * _jitter.y / _target.height, 0)) * _projection;
            _jitterApplied = true;
            }
            catch (Exception error) { Failure = error; }
        }
        public void SetPreparedJitter(Vector2 jitter)
        {
            if (_target == null || _jitterApplied) throw new InvalidOperationException("Set sky jitter after preparation and before culling.");
            _jitter = jitter;
        }
        private void AfterRender(Camera camera)
        { if (camera == _sky && _target != null && _jitterApplied && Failure == null) _renderedFrame = Time.frameCount; }
        public void RequireRendered(int frame)
        {
            if (Failure != null) throw new InvalidOperationException("Sky camera preparation failed.", Failure);
            if (_target == null || _renderedFrame != frame) throw new InvalidOperationException("Sky background did not render before gameplay; refusing stale scene colour.");
        }
        public void Restore()
        {
            if (_target == null) return;
            if (_sky != null)
            {
                if (_sky.targetTexture == _target) _sky.targetTexture = null;
                _sky.allowMSAA = _msaa;
                if (_automaticProjection) _sky.ResetAspect(); else _sky.aspect = _aspect;
                if (_jitterApplied)
                {
                    _sky.nonJitteredProjectionMatrix = _nonJittered;
                    if (_automaticProjection) _sky.ResetProjectionMatrix(); else _sky.projectionMatrix = _projection;
                }
            }
            _jitterApplied = false; _target = null;
        }
        public void Dispose() { Restore(); Camera.onPreCull -= BeforeCull; Camera.onPostRender -= AfterRender; }
    }

    // Retry transient startup eligibility without scanning the scene every frame.
    // Camera switches and explicit Off/on requests can retry immediately.
    public sealed class UpscalingCameraSetupThrottle
    {
        private Camera _camera;
        private float _next;
        public bool Allow(Camera camera, float now)
        {
            if (camera == _camera && now < _next) return false;
            _camera = camera; _next = now + 1; return true;
        }
        public void Reset() { _camera = null; _next = 0; }
    }
}
