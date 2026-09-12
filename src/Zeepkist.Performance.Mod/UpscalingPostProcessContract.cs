#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Validated context adapter only. Does not install a Harmony patch or enable upscaling.</summary>
    public sealed class UpscalingPostProcessContract
    {
        public const string AssemblySha256 = "3B59A3DA5E8874BF47C070EAAC7A551297B9B0EBA78D375D627AB69348B440A0";
        public readonly MethodInfo RenderMethod, TemporalPredicate;
        public readonly int TemporalPredicateOffset;
        private readonly Type _context;
        private readonly FieldInfo _descriptor;
        private readonly PropertyInfo[] _dimensions;
        private static readonly HashSet<object> ActiveContexts = new HashSet<object>();
        private static readonly HashSet<object> AaContexts = new HashSet<object>();
        private static readonly HashSet<Component> AaLayers = new HashSet<Component>();
        private readonly FieldInfo _layerAa;
        private readonly PropertyInfo _contextAa;

        public UpscalingPostProcessContract(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            string hash;
            using (var stream = File.OpenRead(assembly.Location))
            using (var sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (hash != AssemblySha256) throw new NotSupportedException("Shipped post-processing assembly hash is not validated.");
            const string prefix = "UnityEngine.Rendering.PostProcessing.";
            _context = assembly.GetType(prefix + "PostProcessRenderContext", true);
            Type layer = assembly.GetType(prefix + "PostProcessLayer", true);
            Type taa = assembly.GetType(prefix + "TemporalAntialiasing", true);
            _layerAa = layer.GetField("antialiasingMode");
            _contextAa = _context.GetProperty("antialiasing");
            if (_layerAa == null || !_layerAa.FieldType.IsEnum || _contextAa == null ||
                _contextAa.PropertyType != _layerAa.FieldType || _contextAa.GetSetMethod(true) == null ||
                !Enum.IsDefined(_layerAa.FieldType, "None"))
                throw new NotSupportedException("Post-processing antialiasing layout changed.");
            RenderMethod = RequireMethod(layer, "Render", BindingFlags.Public, typeof(void), _context);
            TemporalPredicate = RequireMethod(_context, "IsTemporalAntialiasingActive", BindingFlags.Public, typeof(bool));
            // The shipped TAA renderer is internal, not public.
            MethodInfo temporalRender = RequireMethod(taa, "Render", BindingFlags.NonPublic, typeof(void), _context);
            MethodInfo builtins = RequireMethod(layer, "RenderBuiltins", BindingFlags.NonPublic,
                typeof(int), _context, typeof(bool), typeof(int), typeof(int));
            int predicate = -1, temporal = -1, builtin = -1;
            foreach (var call in ReadCalls(RenderMethod))
            {
                if (call.Value == TemporalPredicate) RecordUnique(ref predicate, call.Key);
                if (call.Value == temporalRender) RecordUnique(ref temporal, call.Key);
                if (call.Value == builtins) RecordUnique(ref builtin, call.Key);
            }
            if (predicate < 0 || temporal <= predicate || builtin <= temporal)
                throw new NotSupportedException("Expected unique TAA predicate/render/builtins order is absent.");
            TemporalPredicateOffset = predicate;
            _descriptor = _context.GetField("m_sourceDescriptor", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_descriptor == null || _descriptor.FieldType != typeof(RenderTextureDescriptor))
                throw new NotSupportedException("Post-processing source descriptor layout changed.");
            _dimensions = new PropertyInfo[4];
            string[] names = { "width", "height", "screenWidth", "screenHeight" };
            for (int i = 0; i < names.Length; i++)
            {
                _dimensions[i] = _context.GetProperty(names[i]);
                if (_dimensions[i] == null || _dimensions[i].PropertyType != typeof(int) ||
                    _dimensions[i].GetGetMethod() == null || _dimensions[i].GetSetMethod(true) == null)
                    throw new NotSupportedException("Post-processing dimension layout changed: " + names[i]);
            }
        }

        // Acquire before SetupContext and before camera culling/jitter configuration.
        // This controls only post-process AA; camera MSAA is owned by the coordinator.
        // Caller must reset vanilla temporal history when ending a sustained takeover.
        public IDisposable SuspendAntialiasing(Component layer, object context)
        {
            if (layer == null || layer.GetType() != RenderMethod.DeclaringType || context == null || context.GetType() != _context)
                throw new ArgumentException("Wrong post-processing layer/context.");
            var camera = _context.GetProperty("camera").GetValue(context) as Camera;
            if (camera == null || layer.GetComponent<Camera>() != camera)
                throw new ArgumentException("Post-processing layer and context camera differ.");
            if (AaLayers.Contains(layer) || AaContexts.Contains(context) || ActiveContexts.Contains(context))
                throw new InvalidOperationException("AA ownership overlaps an active layer/context transaction.");
            AaLayers.Add(layer); AaContexts.Add(context);
            AaLease lease;
            try { lease = new AaLease(this, layer, context); }
            catch { AaLayers.Remove(layer); AaContexts.Remove(context); throw; }
            try
            {
                object none = Enum.Parse(_layerAa.FieldType, "None");
                _layerAa.SetValue(layer, none); _contextAa.SetValue(context, none);
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }

        private sealed class AaLease : IDisposable
        {
            private readonly UpscalingPostProcessContract _owner;
            private readonly Component _layer;
            private object _context;
            private readonly object _layerMode, _contextMode;
            public AaLease(UpscalingPostProcessContract owner, Component layer, object context)
            {
                _owner = owner; _layer = layer; _context = context;
                _layerMode = owner._layerAa.GetValue(layer);
                _contextMode = owner._contextAa.GetValue(context);
            }
            public void Dispose()
            {
                if (_context == null) return;
                try
                {
                    if (_layer != null) _owner._layerAa.SetValue(_layer, _layerMode);
                    _owner._contextAa.SetValue(_context, _contextMode);
                }
                finally { AaLayers.Remove(_layer); AaContexts.Remove(_context); _context = null; }
            }
        }

        // Future guarded TAA-position hook must retain this lease through downstream
        // post-processing, then dispose in a finalizer. Output target remains caller-owned.
        public IDisposable BeginOutput(object context, RenderTargetIdentifier output, int width, int height)
        {
            if (context == null || context.GetType() != _context) throw new ArgumentException("Wrong context type.");
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
            if (_context.GetProperty("camera").GetValue(context) as Camera == null ||
                (bool)_context.GetProperty("stereoActive").GetValue(context) ||
                (int)_context.GetProperty("numberOfEyes").GetValue(context) != 1)
                throw new NotSupportedException("Only initialized mono post-processing contexts are validated.");
            if (!ActiveContexts.Add(context)) throw new InvalidOperationException("Post-processing context already owned.");
            OutputLease lease;
            try { lease = new OutputLease(this, context); }
            catch { ActiveContexts.Remove(context); throw; }
            try
            {
                _context.GetProperty("source").SetValue(context, output);
                int[] sizes = { width, height, width, height };
                for (int i = 0; i < sizes.Length; i++) _dimensions[i].SetValue(context, sizes[i]);
                var descriptor = (RenderTextureDescriptor)_descriptor.GetValue(context);
                descriptor.width = width; descriptor.height = height;
                _descriptor.SetValue(context, descriptor);
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }

        private sealed class OutputLease : IDisposable
        {
            private readonly UpscalingPostProcessContract _owner;
            private object _context;
            private readonly object _source, _descriptor;
            private readonly object[] _sizes = new object[4];
            public OutputLease(UpscalingPostProcessContract owner, object context)
            {
                _owner = owner; _context = context;
                _source = owner._context.GetProperty("source").GetValue(context);
                _descriptor = owner._descriptor.GetValue(context);
                for (int i = 0; i < 4; i++) _sizes[i] = owner._dimensions[i].GetValue(context);
            }
            public void Dispose()
            {
                if (_context == null) return;
                try
                {
                    _owner._context.GetProperty("source").SetValue(_context, _source);
                    for (int i = 0; i < 4; i++) _owner._dimensions[i].SetValue(_context, _sizes[i]);
                    _owner._descriptor.SetValue(_context, _descriptor);
                }
                finally { ActiveContexts.Remove(_context); _context = null; }
            }
        }

        private static MethodInfo RequireMethod(Type type, string name, BindingFlags visibility,
            Type returnType, params Type[] parameters)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.DeclaredOnly | visibility,
                null, parameters, null);
            if (method == null || method.ReturnType != returnType || method.IsGenericMethod)
                throw new NotSupportedException($"Post-processing method signature changed: {type.FullName}.{name}; visibility={visibility}, return={returnType.Name}, parameters=({string.Join(", ", Array.ConvertAll(parameters, p => p.Name))})");
            return method;
        }

        private static void RecordUnique(ref int result, int offset)
        {
            if (result != -1) throw new NotSupportedException("Post-processing anchor is ambiguous.");
            result = offset;
        }

        private static IEnumerable<KeyValuePair<int, MethodBase>> ReadCalls(MethodInfo method)
        {
            var codes = new Dictionary<short, OpCode>();
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (field.FieldType == typeof(OpCode))
                {
                    var code = (OpCode)field.GetValue(null);
                    codes[code.Value] = code;
                }
            byte[] il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) throw new NotSupportedException("Managed post-processing IL is unavailable.");
            for (int offset = 0; offset < il.Length;)
            {
                int start = offset;
                short value = il[offset++];
                if (value == 0xfe)
                {
                    if (offset >= il.Length) throw new NotSupportedException("Truncated IL opcode.");
                    value = unchecked((short)(0xfe00 | il[offset++]));
                }
                if (!codes.TryGetValue(value, out OpCode code)) throw new NotSupportedException("Unknown IL opcode.");
                int size;
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (offset > il.Length - 4) throw new NotSupportedException("Truncated IL switch.");
                        size = checked(4 + 4 * BitConverter.ToInt32(il, offset)); break;
                    default: size = 4; break;
                }
                if (size < 0 || size > il.Length - offset) throw new NotSupportedException("Invalid IL operand size.");
                if (code == OpCodes.Call || code == OpCodes.Callvirt)
                    yield return new KeyValuePair<int, MethodBase>(start, method.Module.ResolveMethod(BitConverter.ToInt32(il, offset)));
                offset += size;
            }
        }
    }
}
