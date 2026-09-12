#nullable disable
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>One command-recording transaction around shipped Render. Keeps
    /// downstream dimensions AND destination at output resolution; restores all
    /// context state in the caller's finalizer. Does not acknowledge GPU submission.</summary>
    public sealed class UpscalingPostProcessTransaction : IDisposable
    {
        private readonly object _context, _destination;
        private readonly PropertyInfo _destinationProperty;
        private IDisposable _arm;
        private bool _disposed;
        public int InsertionCount { get; private set; }
        public CommandBuffer Commands { get; }

        public UpscalingPostProcessTransaction(UpscalingPostProcessContract contract,
            UpscalingPostProcessHook hook, object context, RenderTexture output,
            Func<CommandBuffer, RenderTargetIdentifier, RenderTargetIdentifier> reconstruct)
        {
            if (contract == null || hook == null || context == null || reconstruct == null)
                throw new ArgumentNullException();
            if (output == null || !output.IsCreated() || output.antiAliasing != 1 || output.useDynamicScale ||
                output.dimension != TextureDimension.Tex2D || output.volumeDepth != 1)
                throw new ArgumentException("Created single-sample 2D output required.");
            var type = context.GetType();
            if (type != contract.TemporalPredicate.DeclaringType) throw new ArgumentException("Wrong post-processing context type.");
            Commands = (CommandBuffer)type.GetProperty("command").GetValue(context);
            if (Commands == null) throw new ArgumentException("Post-processing command buffer missing.");
            _context = context;
            _destinationProperty = type.GetProperty("destination");
            _destination = _destinationProperty.GetValue(context);
            try
            {
                // Arm before mutation: a conflicting owner must not affect context.
                _arm = hook.Arm(context, () => {
                    if (++InsertionCount != 1) throw new InvalidOperationException("Duplicate temporal reconstruction.");
                    var source = (RenderTargetIdentifier)type.GetProperty("source").GetValue(context);
                    return contract.BeginOutput(context, reconstruct(Commands, source), output.width, output.height);
                });
                _destinationProperty.SetValue(context, new RenderTargetIdentifier(output));
            }
            catch { Dispose(); throw; }
        }
        public void RequireInsertion()
        {
            if (InsertionCount != 1) throw new InvalidOperationException("Post-processing skipped temporal reconstruction.");
        }
        public void Dispose()
        {
            if (_disposed) return;
            try { _arm?.Dispose(); }
            finally { _arm = null; _destinationProperty.SetValue(_context, _destination); _disposed = true; }
        }
    }
}
