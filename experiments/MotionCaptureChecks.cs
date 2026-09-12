using System;
using UnityEngine;
using ZeepCentraal.GateA.CameraDiagnostic;

internal static class MotionCaptureChecks
{
    public static void Validate()
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBAFloat, false, true);
        var target = RenderTexture.GetTemporary(8, 8, 0);
        var camera = new GameObject("Motion diagnostic lease fixture").AddComponent<Camera>();
        var other = new GameObject("Unrelated motion fixture camera").AddComponent<Camera>();
        camera.enabled = other.enabled = false;
        var active = RenderTexture.active;
        bool srgb = GL.sRGBWrite;
        var observer = new MotionCameraObservation(Debug.Log);
        try
        {
            int buffers = camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.BeforeImageEffects).Length;
            using (var local = new CameraMotionCopy(camera))
            {
                Require(camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.BeforeImageEffects).Length == buffers + 1, "camera-local copy attached");
                bool rejected = false;
                try { local.Measure(); } catch (InvalidOperationException) { rejected = true; }
                Require(rejected, "unexecuted copy rejected by sentinel");
                camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
                camera.Render();
                Require(local.Measure().Contains("capture=BeforeImageEffects/BuiltinMotionVectors"), "real camera command-buffer event executed");
            }
            Require(camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.BeforeImageEffects).Length == buffers, "only own copy buffer removed");
            texture.SetPixels(new[] { new Color(.25f, -.125f, 0, 1), new Color(.25f, -.125f, 0, 1),
                new Color(.25f, -.125f, 0, 1), new Color(.25f, -.125f, 0, 1) });
            texture.Apply();
            RenderTexture.active = target; GL.sRGBWrite = true;
            string result = MotionTextureProbe.Measure(texture);
            Require(result.Contains("invalid=0, moving=4096, positiveX=4096, negativeX=0, positiveY=0, negativeY=4096"), "signed float copy/readback");
            Require(result.Contains("meanX=0.25, meanY=-0.125, peak=0.25"), "linear signed magnitudes");
            Require(result.Contains("over1UV=0, over10UV=0, p99=0.25"), "ordinary motion distribution");
            string comparison = null;
            var reference = new RotationMotionReference(Matrix4x4.identity,
                Matrix4x4.Translate(new Vector3(.5f, -.25f, 0)), 1280, 720);
            MotionTextureProbe.Measure(texture, values => comparison = reference.Compare(values));
            Require(comparison.Contains("meanErrorPx=0, p90ErrorPx=0, oppositeSignMeanErrorPx=640"), "reprojection magnitude and opposite sign reference");
            var zero = new Color[4096];
            Require(new RotationMotionReference(Matrix4x4.identity, Matrix4x4.identity, 1280, 720).Compare(zero)
                .Contains("compared=4096, meanErrorPx=0, p90ErrorPx=0"), "stationary reprojection");
            bool singularRejected = false;
            try { new RotationMotionReference(Matrix4x4.identity, Matrix4x4.zero, 1280, 720); }
            catch (ArgumentException) { singularRejected = true; }
            Require(singularRejected, "singular reprojection rejected");
            var projection = Matrix4x4.Perspective(60, 16f / 9, .1f, 10000);
            var previousView = Matrix4x4.Rotate(Quaternion.Euler(12, 35, 0));
            var currentView = Matrix4x4.Rotate(Quaternion.Euler(12, 35.5f, 0));
            var nearReference = RotationMotionReference.CameraRelative(projection, previousView, projection, currentView, 2560, 1440).Compare(zero);
            previousView.SetColumn(3, new Vector4(200000, -180000, 95000, 1));
            currentView.SetColumn(3, new Vector4(199100, -180100, 95500, 1));
            var farReference = RotationMotionReference.CameraRelative(projection, previousView, projection, currentView, 2560, 1440).Compare(zero);
            Require(nearReference == farReference, "rotation reference invariant to large world translations");
            Require(RotationMotionReference.CameraRelative(projection, previousView, projection, previousView, 2560, 1440).Compare(zero)
                .Contains("compared=4096, meanErrorPx=0, p90ErrorPx=0"), "large-coordinate stationary identity exact");
            texture.SetPixels(new[] { new Color(1157, -2, 0, 1), new Color(1157, -2, 0, 1),
                new Color(1157, -2, 0, 1), new Color(1157, -2, 0, 1) });
            texture.Apply();
            var outlier = MotionTextureProbe.Measure(texture);
            Require(outlier.Contains("peak=1157, over1UV=4096, over10UV=4096, p99=1157"), "finite outliers are reported without clamping");
            Require(RenderTexture.active == target && GL.sRGBWrite, "readback graphics state restored");
            camera.depthTextureMode = DepthTextureMode.DepthNormals;
            observer.Before(camera, "Fixture");
            Require(camera.depthTextureMode == (DepthTextureMode.DepthNormals | DepthTextureMode.Depth | DepthTextureMode.MotionVectors), "depth/motion requested");
            observer.After(other);
            Require((camera.depthTextureMode & DepthTextureMode.MotionVectors) != 0, "unrelated callback cannot restore lease");
            observer.Dispose();
            Require(camera.depthTextureMode == DepthTextureMode.DepthNormals, "shutdown restores exact flags");
            camera.depthTextureMode |= DepthTextureMode.MotionVectors;
            var existingMotion = camera.depthTextureMode; // Unity can add Depth when MotionVectors is requested.
            observer.Before(camera, "Fixture"); observer.Dispose();
            Require(camera.depthTextureMode == existingMotion, "existing motion request preserved");
            observer.Before(camera, null);
            Require(camera.depthTextureMode == existingMotion, "unsupported role unchanged");
            var messages = new System.Collections.Generic.List<string>();
            using (var deferred = new MotionCameraObservation(messages.Add))
            {
                Camera.CameraCallback after = rendered => { if (rendered == camera) deferred.After(camera); };
                Camera.onPostRender += after;
                try
                {
                    for (int i = 0; i < 4; i++)
                    {
                        deferred.Before(camera, "Fixture");
                        camera.Render();
                        Require(!messages.Exists(line => line.StartsWith("Gate A motion pixels:")), "no post-render GPU readback");
                        deferred.Tick(Time.frameCount);
                        Require(!messages.Exists(line => line.StartsWith("Gate A motion pixels:")), "same-frame Tick cannot read");
                        if (i == 3) Require(camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.BeforeImageEffects).Length == buffers + 1,
                            "capture buffer retained after render");
                        deferred.Tick(Time.frameCount + 1);
                        Require(camera.depthTextureMode == existingMotion, "next-frame flags restored");
                        Require(camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.BeforeImageEffects).Length == buffers, "next-frame buffer cleanup");
                    }
                    Require(messages.FindAll(line => line.StartsWith("Gate A motion pixels:")).Count == 1, "one deferred capture");
                    Require(!messages.Exists(line => line.Contains("stopped")), "deferred capture has no failure");
                    deferred.Before(camera, "Fixture");
                    deferred.Tick(Time.frameCount + 1);
                    Require(messages.Exists(line => line.Contains("Missing motion post-render callback")), "missing callback fails closed");
                    Require(camera.depthTextureMode == existingMotion, "missing callback restores flags");
                }
                finally { Camera.onPostRender -= after; }
            }
            var doomed = new GameObject("Destroyed motion camera fixture");
            using (var destroyedObserver = new MotionCameraObservation(messages.Add))
            {
                destroyedObserver.Before(doomed.AddComponent<Camera>(), "Fixture");
                UnityEngine.Object.DestroyImmediate(doomed);
                destroyedObserver.Tick(Time.frameCount + 1);
                Require(messages.Exists(line => line.Contains("Motion camera destroyed before readback")), "destroyed camera cleanup path");
            }
        }
        finally
        {
            observer.Dispose(); RenderTexture.active = active; GL.sRGBWrite = srgb;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(camera.gameObject); UnityEngine.Object.DestroyImmediate(other.gameObject);
        }
        Debug.Log("Gate A motion-capture checks PASSED: signed float GPU readback, state restoration and depth/motion lease; not shipped motion correctness.");
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException("Motion capture check failed: " + message); }
}
