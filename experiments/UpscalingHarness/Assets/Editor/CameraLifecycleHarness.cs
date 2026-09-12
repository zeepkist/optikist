using System;
using UnityEngine;
using ZeepCentraal.Optikist;

// Tests the exact production source copied/hash-checked by the PowerShell runner.
// This is a state transaction test, not a pixel or post-processing integration gate.
public static class CameraLifecycleHarness
{
    public static void Validate()
    {
        var first = new GameObject("Coordinator camera A").AddComponent<Camera>();
        var second = new GameObject("Coordinator camera B").AddComponent<Camera>();
        var target = Target(640, 360);
        var resized = Target(960, 540);
        var coordinator = new UpscalingCameraCoordinator();
        try
        {
            first.allowMSAA = true;
            first.allowDynamicResolution = true;
            first.depthTextureMode = DepthTextureMode.DepthNormals;
            first.useJitteredProjectionMatrixForTransparentRendering = false;
            var projection = Matrix4x4.Perspective(63, 16f / 9, .2f, 300);
            projection.m02 = .13f;
            first.projectionMatrix = projection;
            var nonJittered = Matrix4x4.Perspective(57, 16f / 9, .2f, 300);
            first.nonJitteredProjectionMatrix = nonJittered;
            // Setters can be platform-dependent or affect other camera state. Restoration
            // means the values actually present before ownership, not requested values.
            var baseline = new CameraBaseline(first);
            Debug.Log("Camera lifecycle baseline: " + baseline);
            var culling = first.cullingMatrix;
            var jitter = new Vector2(.25f, -.375f);
            var frame = coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 1);
            Require(frame.ResetHistory && frame.CameraId == first.GetInstanceID(), "first-frame identity/reset");
            Require(first.targetTexture == target && !first.allowMSAA && !first.allowDynamicResolution,
                "internal target and competing camera AA");
            Require(first.depthTextureMode == (DepthTextureMode.DepthNormals | DepthTextureMode.Depth | DepthTextureMode.MotionVectors), "depth/motion flags");
            Require(first.useJitteredProjectionMatrixForTransparentRendering, "transparent jitter");
            Same(first.nonJitteredProjectionMatrix, projection, "unjittered projection");
            Vector4 point = new Vector4(.7f, -.2f, -5, 1);
            Vector4 before = projection * point, after = frame.JitteredProjection * point;
            Require(Mathf.Abs((after.x / after.w - before.x / before.w) * target.width / 2 - jitter.x) < .0001f &&
                Mathf.Abs((after.y / after.w - before.y / before.w) * target.height / 2 - jitter.y) < .0001f,
                "clip-space jitter magnitude/sign");
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 2), "overlapping frame");
            using (var competitor = new UpscalingCameraCoordinator())
                MustReject(() => competitor.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 2), "second owner");
            coordinator.CompleteFrame();
            baseline.AssertRestored(first);
            Same(first.cullingMatrix, culling, "restored culling");
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 1), "duplicate frame identity");

            first.transform.position = new Vector3(1, 2, 3);
            var next = coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 2);
            Require(!next.ResetHistory, "continuous history");
            Same(next.PreviousView, frame.View, "previous camera view");
            coordinator.AbortFrame();
            baseline.AssertRestored(first);
            Require(!coordinator.HistoryValid, "failure discards history");
            frame = coordinator.BeginFrame(first, UpscalingCameraRole.Photomode, target, jitter, false, 3);
            Require(frame.ResetHistory, "reset after failure");
            coordinator.CompleteFrame();
            frame = coordinator.BeginFrame(first, UpscalingCameraRole.Photomode, resized, jitter, false, 4);
            Require(frame.ResetHistory, "resize reset");
            coordinator.CompleteFrame();
            frame = coordinator.BeginFrame(second, UpscalingCameraRole.EditorPlaytest, resized, jitter, true, 5);
            Require(frame.ResetHistory, "camera switch reset");
            coordinator.InvalidateHistory();
            coordinator.CompleteFrame();
            Require(!coordinator.HistoryValid, "mid-frame discontinuity preserved");
            var oldProjection = second.projectionMatrix;
            second.fieldOfView += 10;
            Require(second.projectionMatrix != oldProjection, "automatic projection restored, not frozen");
            frame = coordinator.BeginFrame(second, UpscalingCameraRole.EditorPlaytest, resized, jitter, true, 7);
            Require(frame.ResetHistory, "skipped frame/discontinuity reset");
            coordinator.CompleteFrame();

            first.rect = new Rect(0, 0, .5f, 1);
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 8), "split-screen exclusion");
            first.rect = new Rect(0, 0, 1, 1);
            first.targetTexture = target;
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 8), "existing target exclusion");
            Require(first.targetTexture == target, "rejected target untouched");
            first.targetTexture = null;
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Unsupported, target, jitter, false, 8), "unknown camera exclusion");
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, new Vector2(float.NaN, 0), false, 8), "nonfinite jitter rejection");
            baseline.AssertRestored(first);
            coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 8);
            coordinator.Dispose();
            coordinator.Dispose();
            baseline.AssertRestored(first);
            MustReject(() => coordinator.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 9), "disposed coordinator");
            using (var replacement = new UpscalingCameraCoordinator())
                replacement.BeginFrame(first, UpscalingCameraRole.Gameplay, target, jitter, false, 9);
            baseline.AssertRestored(first);
            using (var projectionCheck = new UpscalingCameraCoordinator())
            {
                projectionCheck.BeginFrame(second, UpscalingCameraRole.Gameplay, target, Vector2.zero, true, 20);
                projectionCheck.CompleteFrame();
                var continuous = projectionCheck.BeginFrame(second, UpscalingCameraRole.Gameplay, target, jitter, true, 21);
                Require(!continuous.ResetHistory, "jitter alone preserves history");
                projectionCheck.CompleteFrame();
                second.fieldOfView += 5;
                var changed = projectionCheck.BeginFrame(second, UpscalingCameraRole.Gameplay, target, jitter, true, 22);
                Require(changed.ResetHistory, "FOV change resets history");
                Same(changed.PreviousProjection, changed.UnjitteredProjection, "reset uses current projection");
                projectionCheck.CompleteFrame();
                var valid = second.projectionMatrix;
                var invalid = valid; invalid.m00 = float.NaN; second.projectionMatrix = invalid;
                MustReject(() => projectionCheck.BeginFrame(second, UpscalingCameraRole.Gameplay, target, jitter, false, 23), "nonfinite projection rejection");
                Require(!projectionCheck.IsFrameActive && second.targetTexture == null, "invalid matrix never acquires camera");
                second.ResetProjectionMatrix();
            }
            Debug.Log($"Upscaling harness camera-lifecycle gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally
        {
            coordinator.Dispose();
            UnityEngine.Object.DestroyImmediate(first.gameObject);
            UnityEngine.Object.DestroyImmediate(second.gameObject);
            target.Release(); resized.Release();
            UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(resized);
        }
    }

    private static RenderTexture Target(int width, int height)
    {
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        if (!target.Create()) throw new InvalidOperationException("Could not create lifecycle target.");
        return target;
    }
    private sealed class CameraBaseline
    {
        private readonly RenderTexture _target;
        private readonly bool _msaa, _dynamicResolution, _transparentJitter;
        private readonly DepthTextureMode _depth;
        private readonly Matrix4x4 _projection, _nonJittered;
        public CameraBaseline(Camera camera)
        {
            _target = camera.targetTexture;
            _msaa = camera.allowMSAA;
            _dynamicResolution = camera.allowDynamicResolution;
            _transparentJitter = camera.useJitteredProjectionMatrixForTransparentRendering;
            _depth = camera.depthTextureMode;
            _projection = camera.projectionMatrix;
            _nonJittered = camera.nonJitteredProjectionMatrix;
        }
        public void AssertRestored(Camera camera)
        {
            Equal(camera.targetTexture, _target, "targetTexture");
            Equal(camera.allowMSAA, _msaa, "allowMSAA");
            Equal(camera.allowDynamicResolution, _dynamicResolution, "allowDynamicResolution");
            Equal(camera.depthTextureMode, _depth, "depthTextureMode");
            Equal(camera.useJitteredProjectionMatrixForTransparentRendering, _transparentJitter,
                "useJitteredProjectionMatrixForTransparentRendering");
            Same(camera.projectionMatrix, _projection, "explicit projection restoration");
            Same(camera.nonJitteredProjectionMatrix, _nonJittered, "nonjittered projection restoration");
        }
        public override string ToString()
        {
            return $"target={_target}, MSAA={_msaa}, dynamicResolution={_dynamicResolution}, depth={_depth}, transparentJitter={_transparentJitter}";
        }
    }
    private static void Equal<T>(T actual, T expected, string field)
    {
        Require(System.Collections.Generic.EqualityComparer<T>.Default.Equals(actual, expected),
            $"{field} restoration: expected={expected}, actual={actual}");
    }
    private static void Same(Matrix4x4 actual, Matrix4x4 expected, string label)
    {
        for (int i = 0; i < 16; i++) Require(Mathf.Abs(actual[i] - expected[i]) < .00001f, label);
    }
    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("Camera lifecycle FAILED: " + label);
    }
    private static void MustReject(Action action, string label)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        catch (InvalidOperationException) { return; }
        catch (NotSupportedException) { return; }
        throw new InvalidOperationException("Camera lifecycle FAILED: did not reject " + label);
    }
}
