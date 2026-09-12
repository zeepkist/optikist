// Diagnostic only. Unity headers are supplied by the pinned installed editor.
#include <Windows.h>
#include <dxgi.h>
#include <cstdint>
#include <mutex>
#if defined(GATE_D3D12)
#include <d3d12.h>
#else
#include <d3d11.h>
#endif
#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#if defined(GATE_D3D12)
#include "IUnityGraphicsD3D12.h"
#else
#include "IUnityGraphicsD3D11.h"
#endif

struct Snapshot
{
    uint32_t version, size, loaded, renderer, callbacks, callbackThread;
    uint32_t device, queue, fence, recording, status;
};
static_assert(sizeof(Snapshot) == 44, "Probe ABI must be stable.");
static std::mutex guard;
static Snapshot state = { 1, sizeof(Snapshot) };
static IUnityGraphics* graphics = nullptr;
#if defined(GATE_D3D12)
static IUnityGraphicsD3D12v7* api = nullptr;
static constexpr UnityGfxRenderer expectedRenderer = kUnityGfxRendererD3D12;
#else
static IUnityGraphicsD3D11* api = nullptr;
static constexpr UnityGfxRenderer expectedRenderer = kUnityGfxRendererD3D11;
#endif
static bool deviceActive = false;

static void UNITY_INTERFACE_API OnDeviceEvent(UnityGfxDeviceEventType eventType)
{
    try
    {
        std::lock_guard<std::mutex> lock(guard);
        deviceActive = eventType == kUnityGfxDeviceEventInitialize || eventType == kUnityGfxDeviceEventAfterReset;
        if (!deviceActive) { state.device = state.queue = state.fence = state.recording = 0; }
    }
    catch (...) { /* Never unwind through Unity's native callback. */ }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* interfaces)
{
    try
    {
        // Only Unity may supply this pointer. No GetProcAddress offsets or fabricated interfaces.
        if (interfaces == nullptr) return;
        graphics = interfaces->Get<IUnityGraphics>();
#if defined(GATE_D3D12)
        api = interfaces->Get<IUnityGraphicsD3D12v7>();
#else
        api = interfaces->Get<IUnityGraphicsD3D11>();
#endif
        {
            std::lock_guard<std::mutex> lock(guard);
            state.loaded = 1;
            state.renderer = graphics != nullptr ? static_cast<uint32_t>(graphics->GetRenderer()) : 0xffffffff;
        }
        if (graphics != nullptr) graphics->RegisterDeviceEventCallback(OnDeviceEvent);
        OnDeviceEvent(kUnityGfxDeviceEventInitialize);
    }
    catch (...) { /* The managed diagnostic will report incomplete initialization. */ }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    try
    {
        if (graphics != nullptr) graphics->UnregisterDeviceEventCallback(OnDeviceEvent);
        std::lock_guard<std::mutex> lock(guard);
        api = nullptr; graphics = nullptr; deviceActive = false; state.loaded = 0;
        state.device = state.queue = state.fence = state.recording = 0;
    }
    catch (...) {}
}

static void UNITY_INTERFACE_API OnRenderEvent(int eventId)
{
    try
    {
        if (eventId != 1) return;
        std::lock_guard<std::mutex> lock(guard);
        ++state.callbacks;
        state.callbackThread = GetCurrentThreadId();
        state.device = state.queue = state.fence = state.recording = 0;
        if (state.loaded == 0 || !deviceActive) { state.status = 2; return; }
        if (state.renderer != static_cast<uint32_t>(expectedRenderer)) { state.status = 3; return; }
        if (api == nullptr) { state.status = 4; return; }
        // Accessors run only here, on Unity's render/submission thread. Do not retain COM pointers.
        state.device = api->GetDevice() != nullptr;
#if defined(GATE_D3D12)
        state.queue = api->GetCommandQueue() != nullptr;
        state.fence = api->GetFrameFence() != nullptr;
        UnityGraphicsD3D12RecordingState recording = {};
        state.recording = api->CommandRecordingState(&recording) && recording.commandList != nullptr;
        state.status = state.device && state.queue && state.fence ? 1 : 5;
#else
        state.status = state.device ? 1 : 5;
#endif
        // No commands, barriers, waits, swapchain operations, AddRef or Release.
    }
    catch (...) { /* No C++ exception crosses the C ABI. */ }
}

extern "C" __declspec(dllexport) UnityRenderingEvent __cdecl GateA_GetRenderEvent()
{
    return OnRenderEvent;
}

extern "C" __declspec(dllexport) int __cdecl GateA_GetSnapshot(uint32_t size, Snapshot* output)
{
    if (output == nullptr || size != sizeof(Snapshot)) return -1;
    try
    {
        std::lock_guard<std::mutex> lock(guard);
        *output = state;
        return 0;
    }
    catch (...) { return -2; }
}
