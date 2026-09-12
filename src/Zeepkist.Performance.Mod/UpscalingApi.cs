using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{

/// <summary>Version 1 contract. Register/unregister only on Unity's main thread.</summary>
public static class UpscalingApi
{
    public const int Version = UpscalingPolicy.ContractVersion;
    private static readonly Dictionary<string, IUpscalingBackend> Backends = new Dictionary<string, IUpscalingBackend>();
    private static readonly Dictionary<string, int> ContextCounts = new Dictionary<string, int>();

    public static IDisposable Register(IUpscalingBackend backend)
    {
        if (backend == null) throw new ArgumentNullException(nameof(backend));
        if (backend.ContractVersion != Version) throw new NotSupportedException("Upscaling contract version mismatch.");
        if (backend.Owner != UpscalingPolicy.RequiredOwner(backend.GraphicsApi))
            throw new ArgumentException("DX11 belongs to Optikist; DX12 belongs to Raykist.", nameof(backend));
        if (backend.Kind == Upscaler.Off || !Enum.IsDefined(typeof(Upscaler), backend.Kind))
            throw new ArgumentException("Invalid backend kind.", nameof(backend));
        string key = Key(backend.Kind, backend.GraphicsApi);
        if (Backends.ContainsKey(key)) throw new InvalidOperationException("Backend already registered: " + key);
        Backends.Add(key, backend);
        ContextCounts.Add(key, 0);
        return new Registration(key, backend);
    }

    public static UpscalingCapability Query(Upscaler kind, UpscalingGraphicsApi api)
    {
        string failure = UpscalingPolicy.EligibilityFailure(kind, api,
            SystemInfo.graphicsDeviceVendorID, SystemInfo.supportsComputeShaders);
        if (failure.Length != 0) return new UpscalingCapability(false, failure);
        if (!Backends.TryGetValue(Key(kind, api), out IUpscalingBackend backend))
            return new UpscalingCapability(false, "Backend has not passed integration gates and is not registered.");
        try { return backend.QueryCapability(); }
        catch (Exception exception) { return new UpscalingCapability(false, "Capability check failed: " + exception.Message); }
    }

    public static IUpscalingContext CreateContext(Upscaler kind, UpscalingGraphicsApi api,
        UpscalingContextDescription description)
    {
        UpscalingCapability capability = Query(kind, api);
        if (!capability.Available) throw new NotSupportedException(capability.Reason);
        string key = Key(kind, api);
        var context = Backends[key].CreateContext(description)
            ?? throw new InvalidOperationException("Backend returned no context.");
        ContextCounts[key]++;
        return new ContextLease(key, context);
    }

    private static string Key(Upscaler kind, UpscalingGraphicsApi api) => api + ":" + kind;

    private sealed class Registration : IDisposable
    {
        private readonly string _key;
        private IUpscalingBackend? _backend;
        public Registration(string key, IUpscalingBackend backend) { _key = key; _backend = backend; }
        public void Dispose()
        {
            if (_backend == null) return;
            if (ContextCounts[_key] != 0) throw new InvalidOperationException("Dispose all backend contexts before unregistering its shaders/native libraries.");
            if (Backends.TryGetValue(_key, out IUpscalingBackend current) && ReferenceEquals(current, _backend))
                Backends.Remove(_key);
            ContextCounts.Remove(_key);
            _backend = null;
        }
    }
    private sealed class ContextLease : IUpscalingContext
    {
        private readonly string _key;
        private IUpscalingContext? _context;
        public ContextLease(string key, IUpscalingContext context) { _key = key; _context = context; }
        private IUpscalingContext Active => _context ?? throw new ObjectDisposedException(nameof(ContextLease));
        public int InputWidth => Active.InputWidth;
        public int InputHeight => Active.InputHeight;
        public void Submit(UnityEngine.Rendering.CommandBuffer commands, UpscalingFrame frame) => Active.Submit(commands, frame);
        public void ResetHistory(UpscalingResetReason reason) => Active.ResetHistory(reason);
        public void Dispose()
        {
            if (_context == null) return;
            _context.Dispose(); // A failed disposal must keep registration/libraries retained.
            _context = null;
            ContextCounts[_key]--;
        }
    }
}

public readonly struct UpscalingCapability
{
    public readonly bool Available;
    public readonly string Reason;
    public UpscalingCapability(bool available, string reason)
    {
        if (!available && string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("An unavailability reason is required.");
        Available = available; Reason = reason ?? string.Empty;
    }
}

public readonly struct UpscalingContextDescription
{
    public readonly int CameraId, OutputWidth, OutputHeight;
    public readonly UpscalingQuality Quality;
    public UpscalingContextDescription(int cameraId, int outputWidth, int outputHeight, UpscalingQuality quality)
    {
        if (outputWidth < 1 || outputHeight < 1) throw new ArgumentOutOfRangeException(nameof(outputWidth));
        if (!Enum.IsDefined(typeof(UpscalingQuality), quality)) throw new ArgumentOutOfRangeException(nameof(quality));
        CameraId = cameraId; OutputWidth = outputWidth; OutputHeight = outputHeight; Quality = quality;
    }
}

public interface IUpscalingBackend
{
    int ContractVersion { get; }
    Upscaler Kind { get; }
    UpscalingGraphicsApi GraphicsApi { get; }
    UpscalingOwner Owner { get; }
    UpscalingCapability QueryCapability();
    IUpscalingContext CreateContext(UpscalingContextDescription description);
}

public interface IUpscalingContext : IDisposable
{
    int InputWidth { get; }
    int InputHeight { get; }
    // Record commands only. Backend must retain native resources until GPU completion.
    void Submit(CommandBuffer commands, UpscalingFrame frame);
    void ResetHistory(UpscalingResetReason reason);
}

/// <summary>Linear HDR, exposure supplied explicitly; jitter is in input pixels.
/// Motion is current-to-previous UV excluding jitter; adapters convert to SDK units.
/// Resources remain owned by caller until recorded GPU work completes.</summary>
public sealed class UpscalingFrame
{
    public int CameraId, FrameId, InputWidth, InputHeight, OutputWidth, OutputHeight;
    public RenderTargetIdentifier Colour, Depth, Motion, OpaqueColour, ReactiveMask, Output;
    public float ExposureScale = 1f;
    public float CameraNear = .1f, CameraFar = 1000f, VerticalFovRadians = Mathf.PI / 3, FrameTimeSeconds = 1f / 60;
    public Vector2 Jitter;
    public Matrix4x4 View, Projection, UnjitteredProjection, PreviousView, PreviousUnjitteredProjection;
    public UpscalingResetReason ResetReason;
}
}
