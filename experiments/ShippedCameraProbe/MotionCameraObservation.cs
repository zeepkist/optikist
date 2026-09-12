using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    internal sealed class MotionCameraObservation : IDisposable
    {
        private sealed class SampleState
        {
            public int Renders, Samples, NextFrame, LastFrame = -1;
            public Vector3 Position; public Quaternion Rotation; public float Fov;
            public float NextTime;
            public Matrix4x4 Projection, View;
        }
        private readonly Dictionary<int, SampleState> _states = new Dictionary<int, SampleState>();
        private readonly Action<string> _log;
        private Camera _camera;
        private DepthTextureMode _baseline;
        private string _role;
        private int _frame;
        private bool _failed;
        private CameraMotionCopy _copy;
        private bool _postSeen;
        private string _sampleLabel;
        private RotationMotionReference _reference;
        public MotionCameraObservation(Action<string> log) { _log = log; }
        public void Before(Camera camera, string role)
        {
            if (_failed || camera == null || role == null) return;
            if (!ReferenceEquals(_camera, null)) { Restore(); _failed = true; _log("Gate A motion capture stopped: overlapping camera transaction."); return; }
            int id = camera.GetInstanceID();
            if (!_states.TryGetValue(id, out var state))
            {
                if (_states.Count >= 16) return;
                _states.Add(id, state = new SampleState());
            }
            if (state.Samples >= 3) return;
            _camera = camera; _role = role; _frame = Time.frameCount;
            _postSeen = false; _sampleLabel = null;
            _baseline = camera.depthTextureMode;
            camera.depthTextureMode = _baseline | DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            try
            {
                if (state.Renders >= 3 && Time.frameCount >= state.NextFrame && Time.realtimeSinceStartup >= state.NextTime)
                    _copy = new CameraMotionCopy(camera);
            }
            catch { Restore(); throw; }
        }
        public void After(Camera camera)
        {
            if (camera == null || camera != _camera) return;
            try
            {
                if (Camera.current != camera || _frame != Time.frameCount)
                    throw new InvalidOperationException("Motion capture callback camera/frame mismatch.");
                if (_postSeen) throw new InvalidOperationException("Duplicate motion post-render callback.");
                _postSeen = true;
                var state = _states[camera.GetInstanceID()];
                var view = camera.worldToCameraMatrix;
                // Raw Unity motion is expressed in camera viewport UV, as validated by
                // TemporalSequence.CheckMotion. GPU render-target projection adds a Y flip.
                var projection = camera.projectionMatrix;
                _reference = null;
                // Actual view rotations, with Transform position as stationary-centre eligibility.
                // This diagnostic assumes a standard camera centre; custom translated views are not validated.
                if (_copy != null && state.LastFrame == Time.frameCount - 1 &&
                    state.Position == camera.transform.position &&
                    !camera.orthographic)
                    _reference = RotationMotionReference.CameraRelative(state.Projection, state.View,
                        projection, view, camera.pixelWidth, camera.pixelHeight);
                state.Projection = projection; state.View = view;
                string context = FormattableString.Invariant($"previousFrame={state.LastFrame}, frameGap={(state.LastFrame < 0 ? -1 : Time.frameCount - state.LastFrame)}, positionDelta={(state.LastFrame < 0 ? 0 : Vector3.Distance(state.Position, camera.transform.position)):G9}, rotationDeltaDegrees={(state.LastFrame < 0 ? 0 : Quaternion.Angle(state.Rotation, camera.transform.rotation)):G9}, fov={camera.fieldOfView:G9}, fovDelta={(state.LastFrame < 0 ? 0 : camera.fieldOfView - state.Fov):G9}");
                state.LastFrame = Time.frameCount; state.Position = camera.transform.position;
                state.Rotation = camera.transform.rotation; state.Fov = camera.fieldOfView;
                state.Renders++;
                if (_copy == null) return;
                state.Samples++; state.NextFrame = Time.frameCount + 120; state.NextTime = Time.realtimeSinceStartup + 5;
                _sampleLabel = $"Gate A motion pixels: camera={camera.GetInstanceID()}, role={_role}, frame={Time.frameCount}, sample={state.Samples}, " +
                    context + $", referenceSpace=camera-relative/transform-centre-assumption, cameraSize={camera.pixelWidth}x{camera.pixelHeight}, ";
            }
            catch (Exception exception) { _failed = true; Restore(); _log("Gate A motion capture stopped: " + exception); }
        }
        public void Tick() => Tick(Time.frameCount);
        // Explicit frame argument permits lifecycle tests after Camera.Render has returned.
        internal void Tick(int currentFrame)
        {
            if (ReferenceEquals(_camera, null) || currentFrame <= _frame) return;
            try
            {
                if (_camera == null) throw new InvalidOperationException("Motion camera destroyed before readback.");
                if (!_postSeen) throw new InvalidOperationException("Missing motion post-render callback.");
                if (_copy != null)
                    _log(_sampleLabel + $"readbackFrame={currentFrame}, " + _copy.Measure(_reference) +
                        "; sampled statistics only, not object/skinning/sign correctness; outliers are reported, not clamped.");
            }
            catch (Exception exception) { _failed = true; _log("Gate A motion capture stopped: " + exception); }
            finally { Restore(); }
        }
        private void Restore()
        {
            _copy?.Dispose(); _copy = null;
            if (_camera != null) _camera.depthTextureMode = _baseline;
            _camera = null;
            _sampleLabel = null; _postSeen = false;
            _reference = null;
        }
        public void Dispose() { Restore(); _states.Clear(); }
        public void Resample()
        {
            if (_failed) { _log("Gate A motion capture remains stopped; restart required after a capture error."); return; }
            Dispose();
            _log("Gate A motion capture rearmed: next eligible camera warms for four renders, then samples at five-second intervals.");
        }
    }
}
