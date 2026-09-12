using System;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class FsrSessionOwnerChecks
{
    public static void Run(Fsr3UpscalerShaders shaders, ComputeShader prepare)
    {
        var lifetime = new ResourceLifetime();
        var owner = new Fsr31SessionOwner(new Fsr31Backend(shaders), prepare, lifetime);
        var source = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        source.SetPixel(0, 0, new Color(.5f, .2f, .1f, 1)); source.Apply();
        int frameId = 0;
        try
        {
            if (owner.Active != null || owner.Requested != Upscaler.Off) throw new Exception("FSR owner did not default Off.");
            for (int context = 0; context < 18; context++)
            {
                var quality = (UpscalingQuality)(context % 3);
                var description = new UpscalingContextDescription(77 + context % 2, 192 + 16 * (context % 2), 128, quality);
                if (!owner.ApplyAtFrameBoundary(Upscaler.Fsr31, description)) throw new Exception(owner.UnavailableReason);
                var session = owner.Active;
                if (!owner.ApplyAtFrameBoundary(Upscaler.Fsr31, description) || !ReferenceEquals(session, owner.Active))
                    throw new Exception("Unchanged settings recreated FSR context.");
                using (var commands = new CommandBuffer())
                for (int frame = 0; frame < 12; frame++)
                {
                    commands.Clear();
                    if (frame == 5) owner.ResetHistory(UpscalingResetReason.SceneChanged);
                    session.Record(commands, new UpscalingFrame
                    {
                        CameraId = description.CameraId, FrameId = ++frameId,
                        InputWidth = session.Inputs.Width, InputHeight = session.Inputs.Height,
                        OutputWidth = description.OutputWidth, OutputHeight = description.OutputHeight,
                        Colour = source, OpaqueColour = source, Depth = source, Motion = source, Output = session.Output
                    }, false, false);
                    Reject(() => owner.ApplyAtFrameBoundary(Upscaler.Off, description));
                    if (owner.Requested != Upscaler.Fsr31 || !ReferenceEquals(session, owner.Active))
                        throw new Exception("Rejected settings change mutated the active owner.");
                    if ((session.LastResetReason != UpscalingResetReason.None) != (frame == 0 || frame == 5))
                        throw new Exception("Owner history reset mismatch.");
                    session.Seal(commands); Graphics.ExecuteCommandBuffer(commands); session.ConfirmSubmitted();
                    // No per-frame GPU readbacks or completion waits in this sequence.
                }
                foreach (var pixel in FsrPreparationChecks.Read(session.Output)) // Test-only, once per context, not per frame.
                    for (int channel = 0; channel < 3; channel++)
                        if (float.IsNaN(pixel[channel]) || float.IsInfinity(pixel[channel])) throw new Exception("Queued sequence produced nonfinite output.");
                if (context == 17)
                {
                    owner.BeginShutdown();
                    if (owner.TryFinishShutdown() || lifetime.Disposed) throw new Exception("Shutdown released source resources before completion.");
                    AsyncGPUReadback.WaitAllRequests();
                    break;
                }
                if (owner.ApplyAtFrameBoundary(Upscaler.Dlss, description) || owner.Active != null || owner.Requested != Upscaler.Dlss || owner.UnavailableReason.Length == 0)
                    throw new Exception("Unavailable choice was silently replaced.");
                if (lifetime.Disposed || owner.PendingRetirements == 0) throw new Exception("Source library/resources released before retirement.");
                AsyncGPUReadback.WaitAllRequests(); // Test-only wait once per retired context.
                owner.Poll();
                if (owner.PendingRetirements != 0) throw new Exception("Context retirement did not complete.");
                owner.ApplyAtFrameBoundary(Upscaler.Off, description);
            }
            owner.BeginShutdown();
            if (!owner.TryFinishShutdown() || !lifetime.Disposed) throw new Exception("Clean shutdown did not release owned source resources.");
            Reject(() => owner.ApplyAtFrameBoundary(Upscaler.Fsr31, new UpscalingContextDescription(1, 64, 64, UpscalingQuality.Quality)));
            owner.Dispose();
            Debug.Log("FSR session owner PASSED: 216 queued dispatches, 18 contexts, three qualities, camera/resize transitions, Off/unsupported fallback, reset propagation and owned-resource shutdown.");
        }
        catch (Exception exception) { Debug.LogException(exception); throw; }
        finally { owner.BeginShutdown(); AsyncGPUReadback.WaitAllRequests(); owner.Dispose(); UnityEngine.Object.DestroyImmediate(source); }
    }
    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception("FSR owner accepted unsafe state transition.");
    }
    private sealed class ResourceLifetime : IDisposable
    {
        public bool Disposed;
        public void Dispose() { if (Disposed) throw new Exception("Owned resources disposed twice."); Disposed = true; }
    }
}
