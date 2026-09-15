using System;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Lifecycle/dispatch integration, not normal-loop object-motion certification.
// Camera.Render and blocking readbacks occur only in this isolated test fixture.
public static class FsrCameraPipelineChecks
{
    public static void Run(Fsr3UpscalerShaders shaders, ComputeShader preparation)
    {
        var camera = new GameObject("FSR camera pipeline fixture").AddComponent<Camera>();
        camera.enabled = false; camera.clearFlags = CameraClearFlags.SolidColor;
        camera.cullingMask = 0; camera.backgroundColor = new Color(.2f, .3f, .4f, 1);
        camera.allowMSAA = true; camera.depthTextureMode = DepthTextureMode.DepthNormals;
        var projection = camera.projectionMatrix; var nonJittered = camera.nonJitteredProjectionMatrix;
        var owner = new Fsr31SessionOwner(new Fsr31Backend(shaders), preparation);
        var pipeline = new Fsr31CameraPipeline(owner);
        CommandBuffer commands = null;
        int frame = 0;
        try
        {
            if (!pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality))
                throw new Exception(pipeline.UnavailableReason);
            if (camera.targetTexture != pipeline.PreparedTarget || pipeline.IsFrameActive ||
                camera.projectionMatrix != projection || camera.nonJitteredProjectionMatrix != nonJittered ||
                !camera.allowMSAA || camera.depthTextureMode != DepthTextureMode.DepthNormals)
                throw new Exception("Early preparation changed state: target=" + (camera.targetTexture == pipeline.PreparedTarget) +
                    ", active=" + pipeline.IsFrameActive + ", projection=" + (camera.projectionMatrix == projection) +
                    ", nonJittered=" + (camera.nonJitteredProjectionMatrix == nonJittered) + ", MSAA=" + camera.allowMSAA + ", depth=" + camera.depthTextureMode);
            pipeline.CancelPreparedTarget(); pipeline.CancelPreparedTarget();
            if (camera.targetTexture != null || pipeline.PreparedTarget != null) throw new Exception("Prepared target cancellation leaked ownership.");
            camera.ResetAspect();
            float aspect = camera.aspect, fov = camera.fieldOfView;
            pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality, restoreAutomaticAspect: true);
            camera.fieldOfView = fov + 1;
            if (camera.projectionMatrix == projection) throw new Exception("Preparation froze subsequent camera-controller projection changes.");
            camera.fieldOfView = fov;
            pipeline.CancelPreparedTarget();
            if (camera.aspect != aspect || camera.projectionMatrix != projection) throw new Exception("Automatic aspect/projection did not restore after cancellation.");
            pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality);
            var foreign = pipeline.Session.PostProcessedColour;
            camera.targetTexture = foreign;
            if (UpscalingCameraCoordinator.UnsupportedReason(camera, UpscalingCameraRole.Gameplay, pipeline.PreparedTarget).Length == 0)
                throw new Exception("Prepared ownership accepted a replaced target.");
            pipeline.CancelPreparedTarget();
            if (camera.targetTexture != foreign) throw new Exception("Cancellation overwrote a foreign camera target.");
            camera.targetTexture = null;
            foreach (UpscalingQuality quality in Enum.GetValues(typeof(UpscalingQuality)))
            {
                for (int iteration = 0; iteration < 3; iteration++)
                {
                    if (iteration == 2) pipeline.Invalidate(UpscalingResetReason.Discontinuity);
                    if (iteration != 1 && !pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, quality))
                        throw new Exception(pipeline.UnavailableReason);
                    if (iteration != 1)
                        Reject(() => pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31,
                            (UpscalingQuality)(((int)quality + 1) % 3), 1, frame + 1, false));
                    if (!pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, quality, 1, ++frame, false, timestampSeconds: frame / 60.0))
                        throw new Exception(pipeline.UnavailableReason);
                    var session = pipeline.Session;
                    if (camera.targetTexture != session.SceneColour || session.SceneColour.depth < 24 ||
                        session.PostProcessedColour.width != session.Output.width || camera.allowMSAA)
                        throw new Exception("Camera pipeline targets/AA invalid.");
                    if (pipeline.Frame.JitterPixels != Fsr31CameraPipeline.Jitter(iteration == 1 ? 1 : 0, session.Inputs.Width, session.Output.width))
                        throw new Exception("Camera pipeline jitter sequence/reset mismatch.");
                    Reject(() => pipeline.BeginShutdown());
                    commands = new CommandBuffer { name = "FSR pipeline owned frame test" };
                    pipeline.Record(commands, BuiltinRenderTextureType.CameraTarget, false);
                    commands.Blit(session.Output, session.PostProcessedColour);
                    pipeline.Seal(commands);
                    camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                    camera.Render();
                    camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                    commands.Dispose(); commands = null;
                    if (iteration == 1)
                    {
                        pipeline.RestoreForPresentation();
                        if (camera.targetTexture != null || !pipeline.IsFrameActive || !session.IsSubmissionPending)
                            throw new Exception("Camera restoration incorrectly acknowledged presentation.");
                        Reject(pipeline.CancelUnsubmitted);
                    }
                    pipeline.ConfirmSubmitted();
                    if ((session.LastResetReason != UpscalingResetReason.None) != (iteration != 1))
                        throw new Exception("Camera pipeline reset did not reach FSR.");
                    foreach (var c in FsrPreparationChecks.Read(session.PostProcessedColour))
                        if (float.IsNaN(c.r) || float.IsInfinity(c.r) || Mathf.Abs(c.r - .2f) > .025f)
                            throw new Exception("Camera pipeline did not dispatch/preserve linear HDR colour.");
                    if (pipeline.IsFrameActive || camera.targetTexture != null || !camera.allowMSAA ||
                        camera.depthTextureMode != DepthTextureMode.DepthNormals || camera.projectionMatrix != projection ||
                        camera.nonJitteredProjectionMatrix != nonJittered || camera.GetCommandBuffers(CameraEvent.BeforeForwardAlpha).Length != 0)
                        throw new Exception("Camera pipeline failed exact restoration/detachment.");
                }
                AsyncGPUReadback.WaitAllRequests(); pipeline.Poll();
            }
            // Spatial reference must retain HDR and submission/retirement contracts,
            // and reset temporal history when reconstruction resumes.
            camera.backgroundColor = new Color(4, 2, .5f, 1);
            for (int i = 0; i < 3; i++)
            {
                bool reference = i < 2;
                pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality);
                pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality,
                    1, ++frame, false, explicitJitter: Vector2.zero, timestampSeconds: frame / 60.0);
                commands = new CommandBuffer { name = "FSR spatial reference transition" };
                pipeline.Record(commands, BuiltinRenderTextureType.CameraTarget, false, spatialReference: reference);
                commands.Blit(pipeline.Session.Output, pipeline.Session.PostProcessedColour);
                pipeline.Seal(commands);
                camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                camera.Render();
                camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                commands.Dispose(); commands = null;
                pipeline.ConfirmSubmitted();
                if (pipeline.Session.LastResetReason == UpscalingResetReason.None)
                    throw new Exception("Spatial reference lost reset on reconstruction resume.");
                foreach (var c in FsrPreparationChecks.Read(pipeline.Session.PostProcessedColour))
                    if (float.IsNaN(c.r) || Mathf.Abs(c.r - 4) > .12f || Mathf.Abs(c.g - 2) > .08f)
                        throw new Exception("Spatial reference/reconstruction transition changed HDR colour: " + c);
            }
            if (!pipeline.Begin(camera, UpscalingCameraRole.Photomode, Upscaler.Fsr31, UpscalingQuality.Quality, 2, ++frame, false)) throw new Exception(pipeline.UnavailableReason);
            pipeline.CancelUnsubmitted(); // No camera.Render: all attached buffers are unsubmitted.
            if (pipeline.IsFrameActive || pipeline.Session != null || camera.targetTexture != null) throw new Exception("Cancellation retained camera ownership.");
            AsyncGPUReadback.WaitAllRequests(); pipeline.Poll();
            if (pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Dlss, UpscalingQuality.Quality, 2, ++frame, false) || camera.targetTexture != null)
                throw new Exception("Unsupported backend changed camera or was substituted.");
            if (pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Off, UpscalingQuality.Quality, 2, ++frame, false)) throw new Exception("Off acquired camera.");
            if (!pipeline.PrepareTarget(camera, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, UpscalingQuality.Quality)) throw new Exception(pipeline.UnavailableReason);
            pipeline.BeginShutdown(); AsyncGPUReadback.WaitAllRequests();
            if (camera.targetTexture != null || pipeline.PreparedTarget != null) throw new Exception("Shutdown left an unrendered prepared target bound.");
            if (!pipeline.TryFinishShutdown()) throw new Exception("Pipeline shutdown did not drain.");
            Debug.Log("FSR camera pipeline PASSED: all qualities, deterministic jitter, reset propagation, HDR dispatch, output targets, cancellation, Off/unsupported fallback, exact camera restoration and GPU retirement.");
        }
        finally
        {
            if (commands != null) { camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands); commands.Clear(); commands.Dispose(); }
            // An exception after Camera.Render is not proof of cancellation. Retain
            // that failing pipeline rather than falsely acknowledging GPU ownership.
            if (!pipeline.IsFrameActive) { pipeline.BeginShutdown(); AsyncGPUReadback.WaitAllRequests(); pipeline.TryFinishShutdown(); }
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
        }
    }
    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception("Unsafe pipeline transition accepted.");
    }
    public static void RunSkyStack(Fsr3UpscalerShaders shaders, ComputeShader preparation)
    {
        var scene = new GameObject("Depth-only gameplay regression").AddComponent<Camera>();
        var sky = new GameObject("Paired dark sky regression").AddComponent<Camera>();
        scene.clearFlags = CameraClearFlags.Depth; scene.cullingMask = 0; scene.depth = 1;
        sky.clearFlags = CameraClearFlags.SolidColor; sky.backgroundColor = new Color(.02f, .03f, .05f, 1);
        sky.cullingMask = 0; sky.depth = 0; sky.allowMSAA = true;
        sky.transform.SetParent(scene.transform, false);
        sky.nearClipPlane = 1000; sky.farClipPlane = 300000;
        var projection = sky.projectionMatrix; var nonJittered = sky.nonJitteredProjectionMatrix; float aspect = sky.aspect;
        var owner = new Fsr31SessionOwner(new Fsr31Backend(shaders), preparation);
        var pipeline = new Fsr31CameraPipeline(owner);
        var lease = new UpscalingSkyCameraLease(scene, sky, false);
        CommandBuffer commands = null;
        int frame = 0;
        try
        {
            // Explicit binding selection: inactive/duplicate references, ambiguity,
            // missing sky, and bounded failed-setup retries across camera switches.
            var inactive = new GameObject("Inactive sky candidate").AddComponent<Camera>();
            try
            {
                inactive.enabled = false;
                if (UpscalingSkyCameraLease.SelectBoundCamera(scene, new[] { scene, null, inactive, sky, sky }) != sky)
                    throw new Exception("Explicit sky binding was not selected.");
                bool rejected = false;
                try { UpscalingSkyCameraLease.SelectBoundCamera(scene, new[] { inactive }); }
                catch (NotSupportedException) { rejected = true; }
                if (!rejected) throw new Exception("Inactive sky binding accepted.");
                inactive.enabled = true; rejected = false;
                try { UpscalingSkyCameraLease.SelectBoundCamera(scene, new[] { inactive, sky }); }
                catch (NotSupportedException) { rejected = true; }
                if (!rejected) throw new Exception("Ambiguous sky bindings accepted.");
                var throttle = new UpscalingCameraSetupThrottle();
                if (!throttle.Allow(scene, 10) || throttle.Allow(scene, 10.5f) || !throttle.Allow(scene, 11) ||
                    !throttle.Allow(sky, 11.1f)) throw new Exception("Camera setup retry throttle failed.");
                throttle.Reset();
                if (!throttle.Allow(sky, 11.2f)) throw new Exception("Off/on setup retry did not reset.");
                Debug.Log("Sky binding and setup retry PASSED: duplicates, inactive/missing, ambiguity, cooldown, camera switch and Off/on.");
            }
            finally { UnityEngine.Object.DestroyImmediate(inactive.gameObject); }
            foreach (UpscalingQuality quality in Enum.GetValues(typeof(UpscalingQuality)))
                for (int iteration = 0; iteration < 2; iteration++)
                {
                    pipeline.PrepareTarget(scene, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, quality);
                    var session = pipeline.Session;
                    var old = RenderTexture.active;
                    RenderTexture.active = session.SceneColour; GL.Clear(true, true, new Color(8, 4, 2, 1)); RenderTexture.active = old;
                    if (frame == 0)
                    {
                        scene.Render();
                        if (FsrPreparationChecks.Read(session.SceneColour)[0].r < 7)
                            throw new Exception("Negative control did not reproduce stale colour behind depth-only gameplay.");
                    }
                    Vector2 jitter = pipeline.PreparedJitter;
                    lease.Prepare(session.SceneColour, jitter);
                    Reject(() => lease.RequireRendered(Time.frameCount));
                    sky.Render(); lease.RequireRendered(Time.frameCount);
                    if (sky.targetTexture != scene.targetTexture || sky.allowMSAA)
                        throw new Exception("Sky does not share the scene attachment.");
                    pipeline.Begin(scene, UpscalingCameraRole.Gameplay, Upscaler.Fsr31, quality, 1, ++frame, false,
                        explicitJitter: jitter, timestampSeconds: frame / 60.0);
                    commands = new CommandBuffer { name = "Sky-stack reconstruction regression" };
                    pipeline.Record(commands, BuiltinRenderTextureType.CameraTarget, false);
                    commands.Blit(session.Output, session.PostProcessedColour); pipeline.Seal(commands);
                    scene.AddCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                    scene.Render(); scene.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands);
                    commands.Dispose(); commands = null;
                    pipeline.RestoreForPresentation(); lease.Restore(); pipeline.ConfirmSubmitted();
                    foreach (Color c in FsrPreparationChecks.Read(session.PostProcessedColour))
                        if (Mathf.Abs(c.r - .02f) > .005f || Mathf.Abs(c.b - .05f) > .005f)
                            throw new Exception("Sky stack retained previous colour/after-image: " + c);
                    if (sky.targetTexture != null || scene.targetTexture != null || !sky.allowMSAA ||
                        sky.projectionMatrix != projection || sky.nonJitteredProjectionMatrix != nonJittered || sky.aspect != aspect ||
                        sky.nearClipPlane != 1000 || sky.farClipPlane != 300000 || sky.transform.parent != scene.transform)
                        throw new Exception("Sky stack failed exact state restoration.");
                }
            Debug.Log("Sky stack PASSED: stale-colour negative control, three qualities, matching attachments/jitter, dark-background replacement and exact restoration.");
        }
        finally
        {
            if (commands != null) { scene.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands); commands.Dispose(); }
            lease.Dispose();
            if (!pipeline.IsFrameActive) { pipeline.BeginShutdown(); AsyncGPUReadback.WaitAllRequests(); pipeline.TryFinishShutdown(); }
            UnityEngine.Object.DestroyImmediate(sky.gameObject); UnityEngine.Object.DestroyImmediate(scene.gameObject);
        }
    }
}
