using System;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class UpscalingRegistryChecks
{
    public static void Run()
    {
        var backend = new Backend();
        using (var registration = UpscalingApi.Register(backend))
        {
            var first = UpscalingApi.CreateContext(Upscaler.Fsr31, UpscalingGraphicsApi.Direct3D11, new UpscalingContextDescription(1, 64, 64, UpscalingQuality.Quality));
            var second = UpscalingApi.CreateContext(Upscaler.Fsr31, UpscalingGraphicsApi.Direct3D11, new UpscalingContextDescription(2, 64, 64, UpscalingQuality.Quality));
            Reject(registration.Dispose);
            backend.FailDisposal = true;
            Reject(first.Dispose); Reject(registration.Dispose);
            backend.FailDisposal = false;
            first.Dispose(); first.Dispose(); Reject(registration.Dispose);
            Reject(() => first.ResetHistory(UpscalingResetReason.Discontinuity));
            second.Dispose(); registration.Dispose(); registration.Dispose();
            if (UpscalingApi.Query(Upscaler.Fsr31, UpscalingGraphicsApi.Direct3D11).Available) throw new Exception("Disposed registration remains available.");
        }
        using (UpscalingApi.Register(backend)) { }
        Debug.Log("Upscaling registry lifetime PASSED: multiple contexts, failed disposal retention, unregister/re-register, disposed context rejection.");
    }
    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception("Unsafe registry operation was accepted.");
    }
    private sealed class Backend : IUpscalingBackend
    {
        public bool FailDisposal;
        public int ContractVersion => UpscalingApi.Version;
        public Upscaler Kind => Upscaler.Fsr31;
        public UpscalingGraphicsApi GraphicsApi => UpscalingGraphicsApi.Direct3D11;
        public UpscalingOwner Owner => UpscalingOwner.Optikist;
        public UpscalingCapability QueryCapability() => new UpscalingCapability(true, "Fixture");
        public IUpscalingContext CreateContext(UpscalingContextDescription description) => new Context(this);
    }
    private sealed class Context : IUpscalingContext
    {
        private readonly Backend _backend;
        public Context(Backend backend) { _backend = backend; }
        public int InputWidth => 32;
        public int InputHeight => 32;
        public void Submit(CommandBuffer commands, UpscalingFrame frame) { }
        public void ResetHistory(UpscalingResetReason reason) { }
        public void Dispose() { if (_backend.FailDisposal) throw new InvalidOperationException("Simulated resource retirement not complete."); }
    }
}
