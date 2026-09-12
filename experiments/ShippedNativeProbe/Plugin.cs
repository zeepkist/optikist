using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.GateA
{
    // Diagnostic-only package. Neither production mod references this assembly.
    [BepInPlugin("zeepcentraal.gatea.nativeprobe", "Gate A Native Access Probe", "0.1.0")]
    [BepInProcess("Zeepkist.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            if (!Config.Bind("Diagnostic", "Enabled", false,
                "Opt-in native registration diagnostic. Restart required. No upscaler or GPU workload.").Value)
            {
                Logger.LogInfo("Gate A shipped-game native probe disabled. Set Diagnostic.Enabled=true and restart to test.");
                return;
            }
            try
            {
                if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                    Application.unityVersion != "2021.3.10f1")
                    throw new NotSupportedException("Probe requires Windows x64 Unity 2021.3.10f1 player.");
                string binary;
                switch (SystemInfo.graphicsDeviceType)
                {
                    case GraphicsDeviceType.Direct3D11: binary = "Optikist.GateA.D3D11.dll"; break;
                    case GraphicsDeviceType.Direct3D12: binary = "Raykist.GateA.D3D12.dll"; break;
                    default: throw new NotSupportedException("DX11/DX12 required; no automatic API switch.");
                }
                string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Info.Location), binary));
                string expected = File.ReadAllText(path + ".sha256").Trim();
                string actual;
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Native diagnostic payload SHA256 mismatch.");
                Logger.LogInfo($"Gate A shipped-game native probe BEGIN: API={SystemInfo.graphicsDeviceType}, graphicsMultiThreaded={SystemInfo.graphicsMultiThreaded}, binary={path}, SHA256={actual}");

                // Ordinary P/Invoke metadata, absolute path. No LoadLibrary preload and no
                // manual UnityPluginLoad call. Unity registration is the gate under test.
                var assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(
                    new AssemblyName("GateA.AbsoluteNativeImports"), AssemblyBuilderAccess.Run);
                var type = assembly.DefineDynamicModule("Imports").DefineType("Imports", TypeAttributes.Public);
                DefineImport(type, path, "GateA_GetSnapshot", typeof(int),
                    new[] { typeof(uint), typeof(NativeAccessProbe.Snapshot).MakeByRefType() });
                DefineImport(type, path, "GateA_GetRenderEvent", typeof(IntPtr), Type.EmptyTypes);
                var imports = type.CreateType();
                var reader = (NativeAccessProbe.SnapshotReader)Delegate.CreateDelegate(
                    typeof(NativeAccessProbe.SnapshotReader), imports.GetMethod("GateA_GetSnapshot"));
                var callback = (Func<IntPtr>)Delegate.CreateDelegate(
                    typeof(Func<IntPtr>), imports.GetMethod("GateA_GetRenderEvent"));
                var probe = gameObject.AddComponent<NativeAccessProbe>();
                probe.ReadSnapshot = reader;
                probe.ReadRenderEvent = callback;
                probe.SuccessPrefix = "Gate A shipped-game native-access PASSED";
                probe.Completed = success =>
                {
                    if (success) Logger.LogInfo("Gate A shipped-game native-access complete. GPU submission/lifetime still unverified.");
                    else Logger.LogError("Gate A shipped-game native-access BLOCKED. Preserve Player.log; do not enable native upscalers.");
                    // Native module stays resident until exit, including pending callbacks.
                    probe.enabled = false;
                };
            }
            catch (Exception exception)
            {
                Logger.LogError("Gate A shipped-game native-access BLOCKED: " + exception);
            }
        }

        private static void DefineImport(TypeBuilder type, string path, string name, Type result, Type[] parameters)
        {
            var method = type.DefinePInvokeMethod(name, path, name,
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard, result, parameters, CallingConvention.Cdecl, CharSet.Ansi);
            method.SetImplementationFlags(method.GetMethodImplementationFlags() | MethodImplAttributes.PreserveSig);
        }
    }
}
