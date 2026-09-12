#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Opt-in, main-thread hook. No production caller installs or arms it yet.</summary>
    public sealed class UpscalingPostProcessHook : IDisposable
    {
        private const string Id = "zeepcentraal.optikist.upscaling.temporal-hook";
        private static UpscalingPostProcessHook _current;
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly UpscalingPostProcessContract _contract;
        private readonly Func<object, bool> _vanillaPredicate;
        private readonly Dictionary<object, FrameLease> _frames = new Dictionary<object, FrameLease>();
        private bool _disposed;

        public UpscalingPostProcessHook(UpscalingPostProcessContract contract)
        {
            _contract = contract ?? throw new ArgumentNullException(nameof(contract));
            if (_current != null) throw new InvalidOperationException("Temporal hook already installed.");
            var patches = Harmony.GetPatchInfo(contract.RenderMethod);
            if (patches != null && patches.Owners.Count != 0)
                throw new NotSupportedException("PostProcessLayer.Render already has patches; composition is not validated.");
            // Preserve the original predicate's return and exception behavior without Invoke wrapping.
            var predicate = new DynamicMethod("OptikistVanillaTemporalPredicate", typeof(bool),
                new[] { typeof(object) }, typeof(UpscalingPostProcessHook).Module, true);
            var il = predicate.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, contract.TemporalPredicate.DeclaringType);
            il.Emit(OpCodes.Callvirt, contract.TemporalPredicate);
            il.Emit(OpCodes.Ret);
            _vanillaPredicate = (Func<object, bool>)predicate.CreateDelegate(typeof(Func<object, bool>));
            _current = this;
            try
            {
                _harmony.Patch(contract.RenderMethod,
                    transpiler: new HarmonyMethod(typeof(UpscalingPostProcessHook), nameof(Transpile)),
                    finalizer: new HarmonyMethod(typeof(UpscalingPostProcessHook), nameof(FinalizeFrame)));
            }
            catch
            {
                _harmony.Unpatch(contract.RenderMethod, HarmonyPatchType.All, Id);
                _current = null;
                throw;
            }
        }

        // Caller must have a validated camera frame and suspend all competing post-process AA.
        // Callback records reconstruction and returns the output-context lease. It must roll
        // back its own partial work if it throws before returning that lease.
        public IDisposable Arm(object context, Func<IDisposable> reconstruct)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingPostProcessHook));
            if (context == null || context.GetType() != _contract.TemporalPredicate.DeclaringType)
                throw new ArgumentException("Wrong post-processing context.");
            if (reconstruct == null) throw new ArgumentNullException(nameof(reconstruct));
            if (_frames.ContainsKey(context)) throw new InvalidOperationException("Context already armed.");
            var frame = new FrameLease(this, context, reconstruct);
            _frames.Add(context, frame);
            return frame;
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            var result = new List<CodeInstruction>(instructions);
            int count = 0;
            foreach (var instruction in result)
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                    Equals(instruction.operand, _current._contract.TemporalPredicate))
                {
                    // Mutate only the call, preserving its branch labels and exception blocks.
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = typeof(UpscalingPostProcessHook).GetMethod(nameof(AtTemporalPoint),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    count++;
                }
            if (count != 1) throw new NotSupportedException("Temporal hook requires exactly one validated predicate call.");
            return result;
        }

        internal static bool AtTemporalPoint(object context)
        {
            var hook = _current ?? throw new InvalidOperationException("Temporal hook is not installed.");
            if (context == null) return hook._vanillaPredicate(context);
            if (!hook._frames.TryGetValue(context, out FrameLease frame)) return hook._vanillaPredicate(context);
            if (frame.Entered) throw new InvalidOperationException("Temporal reconstruction submitted twice.");
            frame.Entered = true;
            frame.Output = frame.Reconstruct() ?? throw new InvalidOperationException("Reconstruction returned no output-context lease.");
            return false; // Only the armed frame skips vanilla TAA. BeforeStack/builtins follow normally.
        }

        internal static Exception FinalizeFrame(Exception __exception, object __0)
        {
            var hook = _current;
            if (hook == null || __0 == null || !hook._frames.TryGetValue(__0, out FrameLease frame)) return __exception;
            bool missed = !frame.Entered;
            try { frame.Dispose(); }
            catch (Exception cleanup)
            {
                if (__exception == null) return cleanup;
                Debug.LogException(cleanup); // Preserve the original rendering exception.
            }
            return __exception ?? (missed ? new InvalidOperationException("Armed frame never reached the temporal insertion point.") : null);
        }

        public void Dispose()
        {
            if (_disposed) return;
            if (_frames.Count != 0) throw new InvalidOperationException("Dispose all armed frames before removing the temporal hook.");
            _harmony.Unpatch(_contract.RenderMethod, HarmonyPatchType.All, Id);
            _current = null;
            _disposed = true;
        }

        private sealed class FrameLease : IDisposable
        {
            private readonly UpscalingPostProcessHook _owner;
            private object _context;
            public readonly Func<IDisposable> Reconstruct;
            public bool Entered;
            public IDisposable Output;
            public FrameLease(UpscalingPostProcessHook owner, object context, Func<IDisposable> reconstruct)
            { _owner = owner; _context = context; Reconstruct = reconstruct; }
            public void Dispose()
            {
                if (_context == null) return;
                try { Output?.Dispose(); }
                finally { _owner._frames.Remove(_context); _context = null; }
            }
        }
    }
}
