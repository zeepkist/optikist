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
            foreach (UpscalingQuality quality in Enum.GetValues(typeof(UpscalingQuality)))
            {
                for (int iteration = 0; iteration < 3; iteration++)
                {
                    if (iteration == 2) pipeline.Invalidate(UpscalingResetReason.Discontinuity);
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
            if (!pipeline.Begin(camera, UpscalingCameraRole.Photomode, Upscaler.Fsr31, UpscalingQuality.Quality, 2, ++frame, false)) throw new Exception(pipeline.UnavailableReason);
            pipeline.CancelUnsubmitted(); // No camera.Render: all attached buffers are unsubmitted.
            if (pipeline.IsFrameActive || pipeline.Session != null || camera.targetTexture != null) throw new Exception("Cancellation retained camera ownership.");
            AsyncGPUReadback.WaitAllRequests(); pipeline.Poll();
            if (pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Dlss, UpscalingQuality.Quality, 2, ++frame, false) || camera.targetTexture != null)
                throw new Exception("Unsupported backend changed camera or was substituted.");
            if (pipeline.Begin(camera, UpscalingCameraRole.Gameplay, Upscaler.Off, UpscalingQuality.Quality, 2, ++frame, false)) throw new Exception("Off acquired camera.");
            pipeline.BeginShutdown(); AsyncGPUReadback.WaitAllRequests();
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
}
