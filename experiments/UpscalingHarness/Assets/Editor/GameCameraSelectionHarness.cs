using System;
using UnityEngine;
using ZeepCentraal.Optikist;

public static class GameCameraSelectionHarness
{
    public static void Validate()
    {
        var firstObject = new GameObject("Selection gameplay");
        var secondObject = new GameObject("Selection photo");
        var first = firstObject.AddComponent<Camera>();
        var second = secondObject.AddComponent<Camera>();
        var target = new RenderTexture(64, 64, 24);
        try
        {
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Gameplay);
            Check(second, second, true, 1, true, false, UpscalingCameraRole.Photomode);
            Check(first, second, true, 1, true, false, UpscalingCameraRole.Unsupported);
            Check(first, first, true, 1, false, true, UpscalingCameraRole.EditorPlaytest);
            Check(first, first, true, 1, true, true, UpscalingCameraRole.Photomode);
            Check(first, first, false, 1, false, false, UpscalingCameraRole.Unsupported);
            foreach (int count in new[] { -1, 0, 2, 3, 4 })
                Check(first, first, true, count, false, false, UpscalingCameraRole.Unsupported);
            Check(null, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            Check(first, null, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.enabled = false;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.enabled = true;
            firstObject.SetActive(false);
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            firstObject.SetActive(true);
            first.targetTexture = target;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.targetTexture = null;
            first.rect = new Rect(0, 0, .5f, 1);
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.rect = new Rect(0, 0, 1, 1);
            first.cameraType = CameraType.Reflection;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.cameraType = CameraType.Game;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Gameplay);
            ValidateEffectOrdering(first, second);
            Debug.Log($"Upscaling harness game-camera-selection gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally
        {
            first.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
        }
    }

    private static void ValidateEffectOrdering(Camera camera, Camera other)
    {
        var projection = camera.projectionMatrix;
        var target = camera.targetTexture;
        var fixture = camera.gameObject.AddComponent<InheritedImageEffectOrderingFixture>();
        var foreign = other.gameObject.AddComponent<ImageEffectOrderingFixture>();
        try
        {
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, null).Length == 0)
                throw new InvalidOperationException("Inherited uncoordinated image effect was accepted.");
            fixture.enabled = false;
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, null).Length != 0)
                throw new InvalidOperationException("Disabled image effect blocked fallback.");
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length == 0)
                throw new InvalidOperationException("Disabled validated layer was accepted.");
            fixture.enabled = true;
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length != 0)
                throw new InvalidOperationException("Caller-validated sole image effect was rejected.");
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, foreign).Length == 0)
                throw new InvalidOperationException("Another camera's layer was accepted.");
            var second = camera.gameObject.AddComponent<ImageEffectOrderingFixture>();
            try
            {
                if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length == 0)
                    throw new InvalidOperationException("Additional active image effect was accepted.");
            }
            finally { UnityEngine.Object.DestroyImmediate(second); }
            if (projection != camera.projectionMatrix || target != camera.targetTexture || !fixture.enabled)
                throw new InvalidOperationException("Compatibility guard mutated camera/effect state.");
            Debug.Log("Image-effect compatibility checks PASSED.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
            UnityEngine.Object.DestroyImmediate(foreign);
        }
    }

    private static void Check(Camera callback, Camera authority, bool master, int cars,
        bool photo, bool editor, UpscalingCameraRole expected)
    {
        var projection = callback == null ? Matrix4x4.identity : callback.projectionMatrix;
        var target = callback == null ? null : callback.targetTexture;
        var depth = callback == null ? DepthTextureMode.None : callback.depthTextureMode;
        string reason = UpscalingCameraSelection.UnsupportedReason(callback, authority, master, cars, photo, editor, out var role);
        if (role != expected || (reason.Length == 0) != (expected != UpscalingCameraRole.Unsupported))
            throw new InvalidOperationException($"Camera selection failed: expected={expected}, actual={role}, reason={reason}");
        if (callback != null && (callback.projectionMatrix != projection || callback.targetTexture != target || callback.depthTextureMode != depth))
            throw new InvalidOperationException("Camera selection mutated rendering state.");
    }
}
