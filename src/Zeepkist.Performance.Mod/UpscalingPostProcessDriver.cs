#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Actual shipped-camera callbacks, with explicit acquire/record/finish
    /// ownership. Delegates keep DX11/DX12 dispatch out of this API-neutral driver.
    /// This does not imply that unknown image effects or UI layouts are compatible.</summary>
    public sealed class UpscalingPostProcessDriver : IDisposable
    {
        private const string Id = "zeepcentraal.optikist.upscaling.camera-driver";
        private static UpscalingPostProcessDriver _current;
        private readonly Component _layer;
        private readonly Camera _camera;
        private readonly MethodInfo _preCull;
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly Func<int, bool> _acquire;
        private readonly Func<object, IDisposable> _record;
        private readonly Action<object> _afterRecord;
        private IDisposable _transaction;
        private int _frame = -1, _recorded = -1;
        private bool _pending, _disposed;
        private Component _early;
        private int _attempted = -1, _cullMask;
        public UpscalingPostProcessContract Contract { get; }
        public UpscalingPostProcessHook TemporalHook { get; private set; }
        public Exception Failure { get; private set; }
        public bool Pending => _pending;
        public Action AfterEarlyCull { get; set; }

        public UpscalingPostProcessDriver(Component layer, Camera camera, Func<int, bool> acquire,
            Func<object, IDisposable> record, Action<object> afterRecord)
        {
            if (_current != null) throw new InvalidOperationException("Camera driver already installed.");
            if (layer == null || camera == null || layer.gameObject != camera.gameObject ||
                layer.GetType().FullName != "UnityEngine.Rendering.PostProcessing.PostProcessLayer")
                throw new ArgumentException("Validated post-processing layer and camera required.");
            _layer = layer; _camera = camera;
            _acquire = acquire ?? throw new ArgumentNullException(nameof(acquire));
            _record = record ?? throw new ArgumentNullException(nameof(record));
            _afterRecord = afterRecord ?? throw new ArgumentNullException(nameof(afterRecord));
            Contract = new UpscalingPostProcessContract(layer.GetType().Assembly);
            _preCull = layer.GetType().GetMethod("OnPreCull", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (_preCull == null || _preCull.ReturnType != typeof(void)) throw new NotSupportedException("Post-processing pre-cull layout changed.");
            var patches = Harmony.GetPatchInfo(_preCull);
            if (patches != null && patches.Owners.Count != 0) throw new NotSupportedException("Post-processing pre-cull already patched.");
            try
            {
                TemporalHook = new UpscalingPostProcessHook(Contract);
                _current = this;
                _harmony.Patch(_preCull, prefix: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(BeforeCull)),
                    finalizer: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(CullFinalizer)));
                _harmony.Patch(Contract.RenderMethod,
                    prefix: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(BeforeRender)),
                    finalizer: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(RenderFinalizer)));
            }
            catch { Detach(); throw; }
        }
        private static void BeforeCull(object __instance)
        {
            var s = _current;
            if (s == null || !ReferenceEquals(__instance, s._layer) || s.Failure != null) return;
            s.Acquire(1);
        }
        public void IncludeEarlyHx(UpscalingHxComposite hx)
        {
            if (_early != null || _attempted >= 0 || hx == null || hx.CameraId != _camera.GetInstanceID())
                throw new InvalidOperationException("Configure same-camera Hx before the first frame.");
            var method = hx.Component.GetType().GetMethod("OnPreCull", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(void)) throw new NotSupportedException("Hx pre-cull layout changed.");
            var patches = Harmony.GetPatchInfo(method);
            if (patches != null && patches.Owners.Count != 0) throw new NotSupportedException("Hx pre-cull already patched.");
            _early = hx.Component;
            _harmony.Patch(method, prefix: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(BeforeEarlyCull)),
                finalizer: new HarmonyMethod(typeof(UpscalingPostProcessDriver), nameof(CullFinalizer)));
        }
        private static void BeforeEarlyCull(object __instance)
        {
            var s = _current;
            if (s != null && ReferenceEquals(__instance, s._early) && s.Failure == null) s.Acquire(2);
        }
        private void Acquire(int callback)
        {
            int frame = Time.frameCount;
            if (_attempted == frame)
            {
                if (_pending && (_cullMask & callback) != 0) throw new InvalidOperationException("Repeated same-camera pre-cull callback.");
                _cullMask |= callback; return; // First callback already decided ownership.
            }
            if (_pending) throw new InvalidOperationException("Previous owned camera frame has no completion acknowledgement.");
            _attempted = frame; _cullMask = callback;
            if (!_acquire(frame)) return;
            _frame = frame; _pending = true;
        }
        private static void BeforeRender(object __instance, object __0)
        {
            var s = _current;
            if (s == null || !ReferenceEquals(__instance, s._layer) || !s._pending || s.Failure != null) return;
            if (s._frame != Time.frameCount || s._recorded == s._frame || s._transaction != null ||
                __0.GetType().GetProperty("camera").GetValue(__0) as Camera != s._camera)
                throw new InvalidOperationException("Unexpected camera/context/duplicate Render callback.");
            s._transaction = s._record(__0) ?? throw new InvalidOperationException("Recording must return its state-restoration transaction.");
            s._recorded = s._frame;
        }
        private static Exception RenderFinalizer(object __instance, object __0, Exception __exception)
        {
            var s = _current;
            if (s == null || !ReferenceEquals(__instance, s._layer)) return __exception;
            try
            {
                if (__exception == null && s._transaction != null) s._afterRecord(__0);
            }
            catch (Exception error) { __exception = __exception ?? error; }
            finally
            {
                try { s._transaction?.Dispose(); }
                catch (Exception error) { __exception = __exception ?? error; }
                s._transaction = null;
            }
            if (__exception != null) s.Failure = __exception;
            return __exception; // Never reinterpret failed recording as submitted work.
        }
        private static Exception CullFinalizer(object __instance, Exception __exception)
        {
            var s = _current;
            if (s != null && __exception == null && ReferenceEquals(__instance, s._early) && s._pending)
            {
                try { s.AfterEarlyCull?.Invoke(); }
                catch (Exception error) { __exception = error; }
            }
            if (s != null && (ReferenceEquals(__instance, s._layer) || ReferenceEquals(__instance, s._early)) && __exception != null) s.Failure = __exception;
            return __exception;
        }
        // Called after the complete camera/output chain, not from Render's finalizer.
        public void ConfirmFrameCompleted(int frame)
        {
            if (Failure != null || !_pending || frame != _frame || _recorded != frame || _transaction != null)
                throw new InvalidOperationException("No successful complete camera frame to acknowledge.");
            _pending = false;
        }
        public void Dispose()
        {
            if (_disposed) return;
            if (_pending || Failure != null) throw new InvalidOperationException("Driver has pending/faulted work. Retain GPU resources and explicitly detach the failed driver.");
            Detach();
        }
        // Removes only callback hooks. Makes NO cancellation/completion claim;
        // the caller must restore CPU camera state and retain uncertain GPU resources.
        public void DetachRetainingResources() => Detach();
        private void Detach()
        {
            if (_disposed) return;
            _transaction?.Dispose(); _transaction = null;
            _harmony.UnpatchSelf();
            TemporalHook?.Dispose(); TemporalHook = null;
            if (ReferenceEquals(_current, this)) _current = null;
            _disposed = true;
        }
    }
}
