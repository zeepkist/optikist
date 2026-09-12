using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

// No production registration or vendor SDK. Never unload a callback DLL manually.
public sealed class NativeAccessProbe : MonoBehaviour
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Snapshot
    {
        public uint Version, Size, Loaded, Renderer, Callbacks, CallbackThread;
        public uint Device, Queue, Fence, Recording, Status;
    }
    private static class Dx11
    {
        [DllImport("Optikist.GateA.D3D11", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr GateA_GetRenderEvent();
        [DllImport("Optikist.GateA.D3D11", CallingConvention = CallingConvention.Cdecl)]
        public static extern int GateA_GetSnapshot(uint size, out Snapshot snapshot);
    }
    private static class Dx12
    {
        [DllImport("Raykist.GateA.D3D12", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr GateA_GetRenderEvent();
        [DllImport("Raykist.GateA.D3D12", CallingConvention = CallingConvention.Cdecl)]
        public static extern int GateA_GetSnapshot(uint size, out Snapshot snapshot);
    }
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    public Action<bool> Completed;
    public delegate int SnapshotReader(uint size, out Snapshot snapshot);
    public SnapshotReader ReadSnapshot;
    public Func<IntPtr> ReadRenderEvent;
    public string SuccessPrefix = "Upscaling harness native-access gate PASSED";
    private bool _dx12, _finished;
    private IntPtr _callback;
    private uint _mainThread, _baseline;
    private int _issued;
    private float _deadline;

    private void Start()
    {
        try
        {
            if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer)
                throw new NotSupportedException("Windows-only native diagnostic.");
            _dx12 = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;
            if (!_dx12 && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                throw new NotSupportedException("DX11/DX12 required.");
            _mainThread = GetCurrentThreadId();
            Snapshot snapshot = Read();
            if (snapshot.Loaded != 1)
                throw new InvalidOperationException("DLL loaded but UnityPluginLoad was not called. Native registration gate BLOCKED.");
            _baseline = snapshot.Callbacks;
            _callback = ReadRenderEvent != null ? ReadRenderEvent() :
                (_dx12 ? Dx12.GateA_GetRenderEvent() : Dx11.GateA_GetRenderEvent());
            if (_callback == IntPtr.Zero) throw new InvalidOperationException("Native callback is null.");
            _deadline = Time.realtimeSinceStartup + 10;
            Submit();
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void Update()
    {
        if (_finished) return;
        try
        {
            Snapshot snapshot = Read();
            if (snapshot.Callbacks < _baseline + _issued)
            {
                if (Time.realtimeSinceStartup > _deadline) throw new TimeoutException("Unity render callback was not executed.");
                return;
            }
            if (snapshot.Status != 1 || snapshot.Device != 1 || (_dx12 && (snapshot.Queue != 1 || snapshot.Fence != 1)))
                throw new InvalidOperationException($"Native access gate FAILED: status={snapshot.Status}, loaded={snapshot.Loaded}, renderer={snapshot.Renderer}, device={snapshot.Device}, queue={snapshot.Queue}, fence={snapshot.Fence}");
            if (snapshot.CallbackThread == 0) throw new InvalidOperationException("No callback thread recorded.");
            if (SystemInfo.graphicsMultiThreaded && snapshot.CallbackThread == _mainThread)
                throw new InvalidOperationException("Callback ran on main thread despite multithreaded graphics.");
            Debug.Log($"Native access callback {_issued}: API={SystemInfo.graphicsDeviceType}, graphicsMultiThreaded={SystemInfo.graphicsMultiThreaded}, mainThread={_mainThread}, callbackThread={snapshot.CallbackThread}, device={snapshot.Device}, queue={snapshot.Queue}, fence={snapshot.Fence}, recording={snapshot.Recording}");
            if (_issued < 2) { Submit(); return; }
            Debug.Log($"{SuccessPrefix}: {SystemInfo.graphicsDeviceType}.");
            Debug.Log("Native probe submits no GPU work. Resource transitions, fence lifetime and vendor SDKs remain unvalidated. Success applies only to this process and loading path.");
            Finish(true);
        }
        catch (Exception exception) { Fail(exception); }
    }

    private Snapshot Read()
    {
        uint size = (uint)Marshal.SizeOf(typeof(Snapshot));
        Snapshot snapshot;
        int result = ReadSnapshot != null ? ReadSnapshot(size, out snapshot) :
            (_dx12 ? Dx12.GateA_GetSnapshot(size, out snapshot) : Dx11.GateA_GetSnapshot(size, out snapshot));
        if (result != 0 || snapshot.Version != 1 || snapshot.Size != size)
            throw new InvalidOperationException("Native diagnostic ABI mismatch.");
        return snapshot;
    }
    private void Submit()
    {
        using (var commands = new CommandBuffer { name = "Gate A native access diagnostic" })
        {
            commands.IssuePluginEvent(_callback, 1);
            Graphics.ExecuteCommandBuffer(commands);
        }
        _issued++;
    }
    private void Fail(Exception exception) { Debug.LogException(exception); Finish(false); }
    private void Finish(bool success) { _finished = true; Completed?.Invoke(success); }
}
