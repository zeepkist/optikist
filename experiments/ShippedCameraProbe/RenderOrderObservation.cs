using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
using ZeepCentraal.Optikist;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    internal sealed class RenderOrderObservation : IDisposable
    {
        private const string Id = "zeepcentraal.gatea.cameraprobe.renderorder";
        private const string HxHash = "11D5D90A99AA20EE05AB92B404A281BA72067D46A3D0E2C2B5E203EC0DCA5366";
        private static RenderOrderObservation _active;
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly List<MethodInfo> _methods = new List<MethodInfo>();
        private readonly RenderOrderTrace _trace = new RenderOrderTrace();
        private readonly Action<string> _log;
        private readonly Func<Camera, string> _eligibleRole;
        private bool _failed;

        public RenderOrderObservation(Action<string> log, Func<Camera, string> eligibleRole)
        {
            if (_active != null) throw new InvalidOperationException("Render-order observation already installed.");
            _log = log;
            _eligibleRole = eligibleRole ?? throw new ArgumentNullException(nameof(eligibleRole));
            var pp = FindAssembly("Unity.Postprocessing.Runtime");
            var contract = new UpscalingPostProcessContract(pp);
            var hx = FindAssembly("HxVolumetricLighting");
            using (var stream = File.OpenRead(hx.Location))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != HxHash)
                    throw new NotSupportedException("Hx assembly hash is not validated for observation.");
            _methods.Add(contract.RenderMethod);
            _methods.Add(ImageMethod(contract.RenderMethod.DeclaringType, "OnRenderImage"));
            _methods.Add(ImageMethod(hx.GetType("HxVolumetricImageEffect", true), "OnRenderImage"));
            _methods.Add(ImageMethod(hx.GetType("HxVolumetricImageEffectOpaque", true), "OnRenderImage"));
            _methods.Add(ImageMethod(hx.GetType("HxVolumetricCamera", true), "EventOnRenderImage"));
            foreach (var method in _methods)
            {
                var info = Harmony.GetPatchInfo(method);
                if (info != null && info.Owners.Count != 0)
                    throw new NotSupportedException("Render-order target already patched: " + method.DeclaringType.FullName + "." + method.Name);
            }
            _active = this;
            try
            {
                foreach (var method in _methods)
                    _harmony.Patch(method,
                        prefix: new HarmonyMethod(typeof(RenderOrderObservation), nameof(Enter)),
                        finalizer: new HarmonyMethod(typeof(RenderOrderObservation), nameof(Leave)));
                _log("Gate A render-order observer installed: five hash/signature-validated methods; no argument/return changes, CPU callbacks are not GPU order.");
            }
            catch { Dispose(); throw; }
        }

        private static Assembly FindAssembly(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name == name) return assembly;
            throw new NotSupportedException("Required assembly is not loaded: " + name);
        }
        private static MethodInfo ImageMethod(Type type, string name)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, new[] { typeof(RenderTexture), typeof(RenderTexture) }, null);
            if (method == null || method.ReturnType != typeof(void) || method.GetMethodBody() == null)
                throw new NotSupportedException("Image-effect signature changed: " + type.FullName + "." + name);
            return method;
        }
        private static void Enter(Component __instance, MethodBase __originalMethod)
            => Observe(__instance, __originalMethod, "enter");
        private static Exception Leave(Component __instance, MethodBase __originalMethod, Exception __exception)
        {
            Observe(__instance, __originalMethod, __exception == null ? "exit" : "throw:" + __exception.GetType().Name);
            return __exception; // Preserve the original exception, including object identity.
        }
        private static void Observe(Component instance, MethodBase method, string phase)
        {
            var observer = _active;
            if (observer == null || observer._failed) return;
            try
            {
                var camera = instance == null ? null : instance.GetComponent<Camera>();
                if (camera == null) return;
                string role = observer._eligibleRole(camera);
                if (role == null) return;
                string current = Camera.current == null ? "none" : Camera.current.GetInstanceID().ToString();
                observer._trace.Record(Time.frameCount,
                    $"{camera.GetInstanceID()}/{role}/{method.DeclaringType.Name}.{method.Name}:{phase}[current={current},size={camera.pixelWidth}x{camera.pixelHeight}]");
            }
            catch { observer._failed = true; } // Diagnostic failure must never alter rendering control flow.
        }
        public void Tick()
        {
            if (_active != this) return;
            if (_failed) { _log("Gate A render-order observation failed; stopping its patches without changing rendering settings."); Dispose(); return; }
            var line = _trace.Drain(Time.frameCount);
            if (line != null) _log(line);
        }
        public void SceneBoundary()
        {
            var line = _trace.Drain(Time.frameCount, true);
            if (line != null) _log(line);
            _trace.Reset();
        }
        public void Dispose()
        {
            if (_active != this) return;
            _active = null;
            foreach (var method in _methods) _harmony.Unpatch(method, HarmonyPatchType.All, Id);
            SceneBoundary();
        }
    }
}
