#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    public enum UpscalingCameraRole { Unsupported, Gameplay, Photomode, EditorPlaytest }

    /// <summary>
    /// Main-thread, frame-scoped camera ownership. Not installed into game callbacks yet.
    /// Caller must validate camera role and post-processing layout, suspend competing AA,
    /// call BeginFrame before culling, then CompleteFrame after successful reconstruction.
    /// Every failure/disable path must call AbortFrame. Caller owns all GPU resources.
    /// </summary>
    public sealed class UpscalingCameraCoordinator : IDisposable
    {
        private static readonly HashSet<int> OwnedCameras = new HashSet<int>();
        private Camera _camera;
        private RenderTexture _target;
        private Matrix4x4 _projection, _nonJittered;
        private DepthTextureMode _depth;
        private bool _msaa, _dynamicResolution, _transparentJitter, _automaticProjection;
        private bool _disposed, _historyValid, _invalidateAfterFrame;
        private int _ownedId, _historyCamera, _lastFrame = -1;
        private int _inputWidth, _inputHeight;
        private int _outputWidth, _outputHeight;
        private UpscalingCameraRole _historyRole, _frameRole;
        private Matrix4x4 _previousView, _previousProjection, _frameView;
        public bool IsFrameActive { get { return _camera != null; } }
        public bool HistoryValid { get { return _historyValid; } }

        public static string UnsupportedReason(Camera camera, UpscalingCameraRole role, RenderTexture preparedTarget = null)
        {
            if (camera == null) return "Camera is missing.";
            if (role != UpscalingCameraRole.Gameplay && role != UpscalingCameraRole.Photomode &&
                role != UpscalingCameraRole.EditorPlaytest) return "Camera role is not validated.";
            if (camera.cameraType != CameraType.Game) return "Probe, preview and scene cameras are excluded.";
            if (camera.stereoEnabled) return "Stereo cameras are excluded.";
            if (camera.targetTexture != preparedTarget) return "Existing or changed render-to-texture cameras are excluded.";
            if (camera.rect != new Rect(0, 0, 1, 1) || camera.targetDisplay != 0)
                return "Split-screen and secondary displays are excluded.";
            return string.Empty;
        }

        // Unity does not expose whether projectionMatrix was explicitly overridden.
        // Caller must supply that provenance; never guess by comparing matrix values.
        public UpscalingCameraFrame BeginFrame(Camera camera, UpscalingCameraRole role,
            RenderTexture input, Vector2 jitterPixels, bool restoreAutomaticProjection, int frameId,
            bool targetPrepared = false, Vector2Int? presentationSize = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingCameraCoordinator));
            if (_ownedId != 0) throw new InvalidOperationException("Previous camera frame was not completed or aborted.");
            if (frameId < 0 || frameId <= _lastFrame) throw new InvalidOperationException("Frame identity must increase; double jitter is forbidden.");
            string failure = UnsupportedReason(camera, role, targetPrepared ? input : null);
            if (failure.Length != 0) throw new NotSupportedException(failure);
            if (input == null || !input.IsCreated() || input.antiAliasing != 1 || input.useDynamicScale ||
                input.dimension != TextureDimension.Tex2D || input.volumeDepth != 1 ||
                input.format != RenderTextureFormat.ARGBHalf || input.sRGB || input.depth < 24)
                throw new ArgumentException("A created, linear HDR, single-sample 2D colour/depth target is required.", nameof(input));
            if (!Finite(jitterPixels.x) || !Finite(jitterPixels.y)) throw new ArgumentException("Jitter must be finite.");
            if (!Finite(camera.projectionMatrix) || !Finite(camera.worldToCameraMatrix))
                throw new ArgumentException("Camera view and projection must be finite.");
            int id = camera.GetInstanceID();
            if (!OwnedCameras.Add(id)) throw new InvalidOperationException("Camera is already owned by another upscaling coordinator.");
            _ownedId = id;
            _camera = camera;
            _target = targetPrepared ? null : camera.targetTexture;
            _projection = camera.projectionMatrix;
            _nonJittered = camera.nonJitteredProjectionMatrix;
            _depth = camera.depthTextureMode;
            _msaa = camera.allowMSAA;
            _dynamicResolution = camera.allowDynamicResolution;
            _transparentJitter = camera.useJitteredProjectionMatrixForTransparentRendering;
            _automaticProjection = restoreAutomaticProjection;
            _frameView = camera.worldToCameraMatrix;
            _frameRole = role;
            _invalidateAfterFrame = false;
            var outputSize = presentationSize ?? new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            bool reset = !_historyValid || _historyCamera != id || frameId != _lastFrame + 1 ||
                _inputWidth != input.width || _inputHeight != input.height || _historyRole != role ||
                _outputWidth != outputSize.x || _outputHeight != outputSize.y ||
                !SameProjection(_projection, _previousProjection);
            _lastFrame = frameId;
            _inputWidth = input.width;
            _inputHeight = input.height;
            _outputWidth = outputSize.x;
            _outputHeight = outputSize.y;
            try
            {
                if (!targetPrepared) camera.targetTexture = input;
                camera.allowMSAA = false;
                camera.allowDynamicResolution = false;
                camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
                camera.nonJitteredProjectionMatrix = _projection;
                // Clip-space translation supports perspective, off-axis and orthographic matrices.
                var jittered = Matrix4x4.Translate(new Vector3(2 * jitterPixels.x / input.width,
                    2 * jitterPixels.y / input.height, 0)) * _projection;
                camera.projectionMatrix = jittered;
                camera.useJitteredProjectionMatrixForTransparentRendering = true;
                return new UpscalingCameraFrame(id, frameId, _frameView, _projection,
                    jittered, reset ? _frameView : _previousView,
                    reset ? _projection : _previousProjection, jitterPixels, reset);
            }
            catch { AbortFrame(); throw; }
        }

        public void CompleteFrame()
        {
            if (_camera == null) { AbortFrame(); throw new InvalidOperationException("No live owned camera frame."); }
            _previousView = _frameView;
            _previousProjection = _projection;
            _historyCamera = _ownedId;
            _historyRole = _frameRole;
            _historyValid = false;
            Restore();
            _historyValid = !_invalidateAfterFrame;
        }

        public void InvalidateHistory() { _historyValid = false; _invalidateAfterFrame = true; }
        public void AbortFrame() { _historyValid = false; Restore(); }
        public void Dispose() { AbortFrame(); _disposed = true; }

        private void Restore()
        {
            try
            {
                if (_camera == null) return;
                _camera.targetTexture = _target;
                _camera.allowMSAA = _msaa;
                _camera.allowDynamicResolution = _dynamicResolution;
                _camera.depthTextureMode = _depth;
                _camera.useJitteredProjectionMatrixForTransparentRendering = _transparentJitter;
                _camera.nonJitteredProjectionMatrix = _nonJittered;
                if (_automaticProjection) _camera.ResetProjectionMatrix();
                else _camera.projectionMatrix = _projection;
            }
            finally
            {
                if (_ownedId != 0) OwnedCameras.Remove(_ownedId);
                _ownedId = 0;
                _camera = null;
                _target = null;
            }
        }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        private static bool Finite(Matrix4x4 value)
        {
            for (int i = 0; i < 16; i++) if (!Finite(value[i])) return false;
            return true;
        }
        private static bool SameProjection(Matrix4x4 left, Matrix4x4 right)
        {
            // Compare unjittered input only; deterministic jitter must not reset history.
            for (int i = 0; i < 16; i++) if (Mathf.Abs(left[i] - right[i]) > .000001f) return false;
            return true;
        }
    }

    public readonly struct UpscalingCameraFrame
    {
        public readonly int CameraId, FrameId;
        public readonly Matrix4x4 View, UnjitteredProjection, JitteredProjection, PreviousView, PreviousProjection;
        public readonly Vector2 JitterPixels;
        public readonly bool ResetHistory;
        public UpscalingCameraFrame(int cameraId, int frameId, Matrix4x4 view, Matrix4x4 projection,
            Matrix4x4 jittered, Matrix4x4 previousView, Matrix4x4 previousProjection, Vector2 jitter, bool reset)
        {
            CameraId = cameraId; FrameId = frameId; View = view; UnjitteredProjection = projection;
            JitteredProjection = jittered; PreviousView = previousView; PreviousProjection = previousProjection;
            JitterPixels = jitter; ResetHistory = reset;
        }
    }
}
