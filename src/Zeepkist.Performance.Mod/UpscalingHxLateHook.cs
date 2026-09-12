#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Per-camera handoff: acknowledge the actual post-process image callback,
    /// then bypass exactly the corresponding original Hx composite. No callback disable
    /// or RenderOrder mutation. Caller owns temporal insertion and frame-state checks.</summary>
    public sealed class UpscalingHxLateHook : IDisposable
    {
        private const string Id = "zeepcentraal.optikist.upscaling.hx-late";
        private static UpscalingHxLateHook _current;
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly Component _hx, _layer;
        private readonly Func<int, bool> _consume;
        private readonly Action<int> _confirm;
        private readonly Func<bool> _pending;
        private readonly MethodInfo _late, _image;
        private bool _disposed;
        public Action<int> AfterBypass { get; set; }
        public UpscalingHxLateHook(Component hx, Component layer, Func<int, bool> consume,
            Action<int> confirm, Func<bool> pending)
        {
            if (_current != null) throw new InvalidOperationException("Hx handoff already installed.");
            if (hx == null || layer == null || hx.gameObject != layer.gameObject || layer.GetType().FullName != "UnityEngine.Rendering.PostProcessing.PostProcessLayer")
                throw new ArgumentException("Hx and post-processing must share a camera.");
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) throw new NotSupportedException("Optikist Hx handoff currently validates DX11 only.");
            new UpscalingPostProcessContract(layer.GetType().Assembly);
            _late = new UpscalingHxComposite(hx, hx.GetComponent<Camera>()).LateMethod;
            _image = layer.GetType().GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(RenderTexture), typeof(RenderTexture) }, null);
            if (_image == null || _image.ReturnType != typeof(void)) throw new NotSupportedException("Post-processing image callback changed.");
            foreach (var method in new[] { _late, _image })
            {
                var patches = Harmony.GetPatchInfo(method);
                if (patches != null && patches.Owners.Count != 0) throw new NotSupportedException("Hx handoff conflicts with another image callback patch: " + method.Name);
            }
            _hx = hx; _layer = layer;
            _consume = consume ?? throw new ArgumentNullException(nameof(consume));
            _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
            _pending = pending ?? throw new ArgumentNullException(nameof(pending));
            _current = this;
            try
            {
                _harmony.Patch(_image, postfix: new HarmonyMethod(typeof(UpscalingHxLateHook), nameof(AfterPostProcess)));
                _harmony.Patch(_late, prefix: new HarmonyMethod(typeof(UpscalingHxLateHook), nameof(BeforeLate)));
            }
            catch { Unpatch(); _current = null; throw; }
        }
        private static void AfterPostProcess(object __instance)
        {
            var current = _current;
            if (current != null && ReferenceEquals(__instance, current._layer)) current._confirm(Time.frameCount);
        }
        private static bool BeforeLate(object __instance, RenderTexture __0, RenderTexture __1)
        {
            var current = _current;
            if (current == null || !ReferenceEquals(__instance, current._hx) || !current._consume(Time.frameCount)) return true;
            Graphics.Blit(__0, __1); // Preserve the image-effect chain, without applying Hx twice.
            current.AfterBypass?.Invoke(Time.frameCount);
            return false;
        }
        public void Dispose()
        {
            if (_disposed) return;
            if (_pending()) throw new InvalidOperationException("Finish or cancel the Hx frame before unpatching its handoff.");
            Unpatch(); _current = null; _disposed = true;
        }
        private void Unpatch()
        {
            _harmony.Unpatch(_image, HarmonyPatchType.All, Id);
            _harmony.Unpatch(_late, HarmonyPatchType.All, Id);
        }
        public void DetachRetainingResources()
        {
            if (_disposed) return;
            Unpatch(); _current = null; _disposed = true;
        }
    }
}
