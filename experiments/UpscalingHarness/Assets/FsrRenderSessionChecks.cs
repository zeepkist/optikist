using System;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class FsrRenderSessionChecks
{
    public static void Run(Fsr3UpscalerShaders shaders, ComputeShader prepare)
    {
        foreach (var quality in new[] { UpscalingQuality.Quality, UpscalingQuality.Balanced, UpscalingQuality.Performance })
        {
            var description = new UpscalingContextDescription(77, 192, 128, quality);
            var session = new Fsr31RenderSession(new Fsr31Backend(shaders), prepare, description);
            var queue = new Fsr31RetirementQueue();
            var source = new Texture2D(session.Inputs.Width, session.Inputs.Height, TextureFormat.RGBAFloat, false, true);
            var pixels = new Color[source.width * source.height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(.5f, .2f, .1f, 1);
            source.SetPixels(pixels); source.Apply();
            using (var commands = new CommandBuffer())
            using (var wrong = new CommandBuffer())
            try
            {
                foreach (int frameId in new[] { 1, 2, 4 })
                {
                    commands.Clear();
                    if (frameId == 2) session.ResetHistory(UpscalingResetReason.SceneChanged);
                    var frame = Frame(session, source, frameId);
                    session.Record(commands, frame, false, false);
                    if (session.PreparePostProcessInput(commands, false) != session.Output) throw new Exception("Linear project incurred colour conversion.");
                    var encoded = session.PreparePostProcessInput(commands, true);
                    if (encoded == session.Output) throw new Exception("Gamma project lost output encoding.");
                    Reject(() => session.PreparePostProcessInput(wrong, true), "output encoding on wrong buffer");
                    var expected = frameId == 1 ? UpscalingResetReason.FirstFrame : frameId == 2 ? UpscalingResetReason.SceneChanged : UpscalingResetReason.Discontinuity;
                    if (session.LastResetReason != expected) throw new InvalidOperationException("Session history reason mismatch.");
                    Reject(() => session.Seal(wrong), "wrong command buffer");
                    Reject(() => session.RequestRetirement(), "unsealed retirement");
                    Reject(() => session.Record(commands, frame, false, false), "duplicate unsealed recording");
                    session.Seal(commands);
                    Reject(() => session.PreparePostProcessInput(commands, true), "output encoding after seal");
                    Reject(() => session.RequestRetirement(), "unacknowledged submission");
                    Reject(() => session.Record(commands, frame, false, false), "sealed recording reuse");
                    Graphics.ExecuteCommandBuffer(commands);
                    session.ConfirmSubmitted();
                    foreach (var c in FsrPreparationChecks.Read(encoded))
                        if (float.IsNaN(c.r) || Mathf.Abs(c.r - .735357f) > .02f) throw new Exception("Session Gamma boundary brightness mismatch.");
                    if (frameId == 4)
                    {
                        queue.Retire(session);
                        if (queue.PendingCount != 1 || session.Output == null) throw new InvalidOperationException("GPU work was released before completion acknowledgement.");
                        Reject(() => session.Record(commands, frame, false, false), "retired session reuse");
                    }
                    var result = FsrPreparationChecks.Read(session.Output); // Test-only GPU completion, never used by retirement code.
                    foreach (var colour in result)
                        if (float.IsNaN(colour.r) || float.IsInfinity(colour.r)) throw new InvalidOperationException("Nonfinite session result.");
                }
                AsyncGPUReadback.WaitAllRequests(); // Harness-only completion drain.
                queue.Collect();
                if (queue.PendingCount != 0 || session.Output != null) throw new InvalidOperationException("Completed GPU work was not released.");
                session.Dispose(); session.Dispose();
                commands.Clear();
                session = new Fsr31RenderSession(new Fsr31Backend(shaders), prepare, description);
                var invalid = Frame(session, source, 1); invalid.ExposureScale = float.NaN;
                Reject(() => session.Record(commands, invalid, false, false), "invalid exposure");
                if (commands.sizeInBytes != 0) throw new InvalidOperationException("Invalid frame mutated command buffer.");
                session.Record(commands, Frame(session, source, 1), false, false);
                commands.Clear(); session.DiscardUnsubmitted();
                queue.Retire(session);
                if (queue.PendingCount != 1) throw new InvalidOperationException("Cancelled dispatch bypassed external-consumer retirement.");
                AsyncGPUReadback.WaitAllRequests(); queue.Collect();
                if (queue.PendingCount != 0) throw new InvalidOperationException("Discarded, never-submitted work leaked resources.");
                Debug.Log($"FSR render session lifecycle PASSED: {quality}, history reset/gap, cancellation, wrong-buffer/reuse rejection, asynchronous retirement.");
            }
            catch (Exception error) { Debug.LogException(error); throw; }
            finally { AsyncGPUReadback.WaitAllRequests(); queue.Dispose(); session.Dispose(); UnityEngine.Object.DestroyImmediate(source); }
        }
    }
    private static UpscalingFrame Frame(Fsr31RenderSession session, Texture source, int id) => new UpscalingFrame
    {
        CameraId = 77, FrameId = id, InputWidth = session.Inputs.Width, InputHeight = session.Inputs.Height,
        OutputWidth = session.Output.width, OutputHeight = session.Output.height,
        Colour = source, OpaqueColour = source, Depth = source, Motion = source, Output = session.Output
    };
    private static void Reject(Action action, string label)
    {
        try { action(); } catch (InvalidOperationException) { return; } catch (ArgumentException) { return; }
        throw new Exception("FSR session accepted " + label);
    }
}
