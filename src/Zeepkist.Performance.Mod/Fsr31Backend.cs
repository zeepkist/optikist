#nullable disable
using System;
using FidelityFX;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;

namespace ZeepCentraal.Optikist
{
    // Optikist-only DX11 backend. Registration is gated separately from construction.
    public sealed class Fsr31Backend : IUpscalingBackend
    {
        private readonly Fsr3UpscalerShaders _shaders;
        public Fsr31Backend(Fsr3UpscalerShaders shaders) { _shaders = shaders ?? throw new ArgumentNullException(nameof(shaders)); }
        public int ContractVersion => UpscalingApi.Version;
        public Upscaler Kind => Upscaler.Fsr31;
        public UpscalingGraphicsApi GraphicsApi => UpscalingGraphicsApi.Direct3D11;
        public UpscalingOwner Owner => UpscalingOwner.Optikist;
        public UpscalingCapability QueryCapability()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                return new UpscalingCapability(false, "Optikist FSR requires DX11. DX12 belongs to Raykist.");
            if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsShaderLevel < 50)
                return new UpscalingCapability(false, "FSR requires compute shader model 5.");
            foreach (var format in new[] { GraphicsFormat.R8_UNorm, GraphicsFormat.R8G8B8A8_UNorm,
                GraphicsFormat.R16_SFloat, GraphicsFormat.R16G16_SFloat, GraphicsFormat.R16G16B16A16_SFloat,
                GraphicsFormat.R32_SFloat, GraphicsFormat.R32_UInt, GraphicsFormat.R32G32B32A32_SFloat })
                if (!SystemInfo.IsFormatSupported(format, FormatUsage.LoadStore))
                    return new UpscalingCapability(false, "FSR UAV format unavailable: " + format);
            foreach (var field in typeof(Fsr3UpscalerShaders).GetFields())
            {
                var shader = field.GetValue(_shaders) as ComputeShader;
                if (shader == null || !shader.HasKernel("CS")) return new UpscalingCapability(false, "FSR shader unavailable: " + field.Name);
            }
            return new UpscalingCapability(true, "FSR kernels available; validation remains device-specific.");
        }
        public IUpscalingContext CreateContext(UpscalingContextDescription description)
        {
            var capability = QueryCapability();
            if (!capability.Available) throw new NotSupportedException(capability.Reason);
            return new Context(description, _shaders);
        }
        internal static void ValidateFrame(UpscalingFrame frame, UpscalingContextDescription description, int inputWidth, int inputHeight, int lastFrame)
        {
            if (frame.CameraId != description.CameraId || frame.FrameId <= lastFrame ||
                frame.InputWidth != inputWidth || frame.InputHeight != inputHeight ||
                frame.OutputWidth != description.OutputWidth || frame.OutputHeight != description.OutputHeight)
                throw new ArgumentException("FSR frame identity/dimensions do not match context.");
            if (!Positive(frame.ExposureScale) || !Positive(frame.CameraNear) || !Positive(frame.CameraFar) ||
                frame.CameraFar <= frame.CameraNear || !Positive(frame.VerticalFovRadians) || frame.VerticalFovRadians >= Mathf.PI ||
                !Positive(frame.FrameTimeSeconds) || !Finite(frame.Jitter.x) || !Finite(frame.Jitter.y))
                throw new ArgumentException("FSR exposure/camera/time/jitter parameters are invalid.");
            if (frame.Colour.Equals(default(RenderTargetIdentifier)) || frame.Depth.Equals(default(RenderTargetIdentifier)) ||
                frame.Motion.Equals(default(RenderTargetIdentifier)) || frame.Output.Equals(default(RenderTargetIdentifier)))
                throw new ArgumentException("FSR colour/depth/motion/output resources are required.");
        }
        private static bool Positive(float value) => value > 0 && !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private sealed class Context : IUpscalingContext
        {
            private readonly UpscalingContextDescription _description;
            private readonly Fsr3UpscalerShaders _shaders;
            private Fsr3UpscalerContext _context;
            private bool _reset = true, _disposed;
            private int _lastFrame = -1;
            public int InputWidth { get; }
            public int InputHeight { get; }
            public Context(UpscalingContextDescription description, Fsr3UpscalerShaders shaders)
            {
                _description = description;
                InputWidth = Math.Max(1, Mathf.RoundToInt(description.OutputWidth / (float)UpscalingPolicy.FsrScale(description.Quality)));
                InputHeight = Math.Max(1, Mathf.RoundToInt(description.OutputHeight / (float)UpscalingPolicy.FsrScale(description.Quality)));
                _shaders = shaders.DeepCopy();
                try { _context = Fsr3Upscaler.CreateContext(new Vector2Int(description.OutputWidth, description.OutputHeight),
                    new Vector2Int(InputWidth, InputHeight), _shaders, Fsr3Upscaler.InitializationFlags.EnableHighDynamicRange); }
                catch { _shaders.Dispose(); throw; }
            }
            public void Submit(CommandBuffer commands, UpscalingFrame frame)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(Context));
                if (commands == null || frame == null) throw new ArgumentNullException();
                ValidateFrame(frame, _description, InputWidth, InputHeight, _lastFrame);
                _context.Dispatch(new Fsr3Upscaler.DispatchDescription
                {
                    Color = new ResourceView(frame.Colour), Depth = new ResourceView(frame.Depth), MotionVectors = new ResourceView(frame.Motion),
                    Output = new ResourceView(frame.Output), Reactive = new ResourceView(frame.ReactiveMask),
                    RenderSize = new Vector2Int(InputWidth, InputHeight), UpscaleSize = new Vector2Int(frame.OutputWidth, frame.OutputHeight),
                    // API motion is current-to-previous UV; preprocessing must negate raw Unity motion.
                    MotionVectorScale = new Vector2(InputWidth, InputHeight), JitterOffset = frame.Jitter,
                    PreExposure = frame.ExposureScale, FrameTimeDelta = frame.FrameTimeSeconds,
                    // The public frame uses geometric near < far. The upstream debug
                    // contract expects reversed endpoints for reversed Z; its depth
                    // coefficient calculation normalizes min/max, so output is unchanged.
                    CameraNear = SystemInfo.usesReversedZBuffer ? frame.CameraFar : frame.CameraNear,
                    CameraFar = SystemInfo.usesReversedZBuffer ? frame.CameraNear : frame.CameraFar,
                    CameraFovAngleVertical = frame.VerticalFovRadians,
                    ViewSpaceToMetersFactor = 1,
                    Reset = _reset || frame.ResetReason != UpscalingResetReason.None || (_lastFrame >= 0 && frame.FrameId != _lastFrame + 1)
                }, commands);
                _lastFrame = frame.FrameId; _reset = false;
            }
            public void ResetHistory(UpscalingResetReason reason) { if (_disposed) throw new ObjectDisposedException(nameof(Context)); _reset = true; }
            // Caller must detach command buffers and finish submitted GPU work before disposal.
            public void Dispose() { if (_disposed) return; _disposed = true; _context?.Destroy(); _context = null; _shaders.Dispose(); }
        }
    }
}
