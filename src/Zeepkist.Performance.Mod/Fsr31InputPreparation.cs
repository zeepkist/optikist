#nullable disable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    // Camera-local resources. Caller detaches recording and completes GPU work
    // before disposal/recreation. No globals, native pointers or GPU readbacks.
    public sealed class Fsr31InputPreparation : IDisposable
    {
        private ComputeShader _shader;
        private readonly int _kernel;
        private readonly int _outputKernel;
        public RenderTexture Colour { get; private set; }
        public RenderTexture Depth { get; private set; }
        public RenderTexture Motion { get; private set; }
        public RenderTexture Reactive { get; private set; }
        public int Width { get; }
        public int Height { get; }
        public Fsr31InputPreparation(ComputeShader shader, int width, int height)
        {
            if (shader == null || !shader.HasKernel("Prepare") || !shader.HasKernel("EncodePostProcess")) throw new ArgumentException("FSR input/output preparation kernel missing.");
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width; Height = height;
            _shader = UnityEngine.Object.Instantiate(shader); _kernel = _shader.FindKernel("Prepare");
            _outputKernel = _shader.FindKernel("EncodePostProcess");
            try
            {
                Colour = Target(RenderTextureFormat.ARGBHalf, "colour");
                Depth = Target(RenderTextureFormat.RFloat, "depth");
                Motion = Target(RenderTextureFormat.RGFloat, "motion");
                Reactive = Target(RenderTextureFormat.RFloat, "reactive");
            }
            catch { Dispose(); throw; }
        }
        public void Record(CommandBuffer commands, RenderTargetIdentifier colour, RenderTargetIdentifier opaque,
            RenderTargetIdentifier depth, RenderTargetIdentifier unityMotion, bool gammaEncoded,
            bool flipColour = false, bool flipDepth = false, bool flipMotion = false, bool depthIsAttachment = false)
        {
            if (_shader == null) throw new ObjectDisposedException(nameof(Fsr31InputPreparation));
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            foreach (var resource in new[] { colour, opaque, depth, unityMotion })
                if (resource.Equals(default(RenderTargetIdentifier))) throw new ArgumentException("All four FSR input resources are required.");
            commands.SetComputeIntParam(_shader, "Width", Width); commands.SetComputeIntParam(_shader, "Height", Height);
            commands.SetComputeIntParam(_shader, "GammaEncoded", gammaEncoded ? 1 : 0);
            commands.SetComputeIntParam(_shader, "FlipColour", flipColour ? 1 : 0);
            commands.SetComputeIntParam(_shader, "FlipDepth", flipDepth ? 1 : 0);
            commands.SetComputeIntParam(_shader, "FlipMotion", flipMotion ? 1 : 0);
            Bind(commands, "SourceColour", colour); Bind(commands, "SourceOpaque", opaque);
            if (depthIsAttachment) commands.SetComputeTextureParam(_shader, _kernel, "SourceDepth", depth, 0, RenderTextureSubElement.Depth);
            else Bind(commands, "SourceDepth", depth);
            Bind(commands, "SourceMotion", unityMotion);
            Bind(commands, "PreparedColour", Colour); Bind(commands, "PreparedDepth", Depth);
            Bind(commands, "PreparedMotion", Motion); Bind(commands, "ReactiveMask", Reactive);
            commands.DispatchCompute(_shader, _kernel, (Width + 7) / 8, (Height + 7) / 8, 1);
        }
        private void Bind(CommandBuffer commands, string name, RenderTargetIdentifier target) => commands.SetComputeTextureParam(_shader, _kernel, name, target);
        public void EncodePostProcess(CommandBuffer commands, RenderTexture linearOutput, RenderTexture gammaInput)
        {
            if (_shader == null) throw new ObjectDisposedException(nameof(Fsr31InputPreparation));
            if (commands == null || linearOutput == null || gammaInput == null) throw new ArgumentNullException();
            if (linearOutput == gammaInput || !linearOutput.IsCreated() || !gammaInput.IsCreated() ||
                linearOutput.width != gammaInput.width || linearOutput.height != gammaInput.height ||
                !gammaInput.enableRandomWrite || gammaInput.sRGB || gammaInput.format != RenderTextureFormat.ARGBHalf)
                throw new ArgumentException("Distinct matching linear HDR output targets required.");
            commands.SetComputeIntParam(_shader, "OutputWidth", linearOutput.width);
            commands.SetComputeIntParam(_shader, "OutputHeight", linearOutput.height);
            commands.SetComputeTextureParam(_shader, _outputKernel, "LinearOutput", linearOutput);
            commands.SetComputeTextureParam(_shader, _outputKernel, "PostProcessInput", gammaInput);
            commands.DispatchCompute(_shader, _outputKernel, (linearOutput.width + 7) / 8, (linearOutput.height + 7) / 8, 1);
        }
        private RenderTexture Target(RenderTextureFormat format, string name)
        {
            if (!SystemInfo.SupportsRenderTextureFormat(format) || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(format))
                throw new NotSupportedException("FSR preparation UAV unsupported: " + format);
            var texture = new RenderTexture(Width, Height, 0, format, RenderTextureReadWrite.Linear)
                { name = "Optikist FSR " + name, enableRandomWrite = true, filterMode = FilterMode.Point };
            if (!texture.Create()) { UnityEngine.Object.DestroyImmediate(texture); throw new InvalidOperationException("FSR preparation allocation failed."); }
            return texture;
        }
        public void Dispose()
        {
            foreach (var target in new[] { Colour, Depth, Motion, Reactive })
                if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            Colour = Depth = Motion = Reactive = null;
            if (_shader != null) UnityEngine.Object.DestroyImmediate(_shader);
            _shader = null;
        }
    }
}
