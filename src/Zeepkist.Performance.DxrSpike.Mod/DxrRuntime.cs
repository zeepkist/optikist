using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal static class DxrRuntime
{
    private static readonly DxrRecenterScheduler RecenterScheduler = new DxrRecenterScheduler();
    private static readonly DxrProbeSuspension ProbeSuspension = new DxrProbeSuspension();

    private static ManualLogSource? _logger;
    private static DxrOptions? _options;
    private static DxrAssets? _assets;
    private static DxrGeometryBuilder? _geometryBuilder;
    private static DxrFrameRenderer? _frameRenderer;
    private static Camera? _camera;
    private static DxrCapabilityFailure _lastFailure = (DxrCapabilityFailure)(-1);
    private static bool _faulted;
    private static bool _readyCenterMarked;

    public static void Initialize(ManualLogSource logger, DxrOptions options)
    {
        _logger = logger;
        _options = options;
        options.Normalize();
        logger.LogInfo(
            $"DXR spike loaded (default {(options.Enabled ? "enabled" : "disabled")}). " +
            $"Graphics API={SystemInfo.graphicsDeviceType}; ray tracing={SystemInfo.supportsRayTracing}.");
    }

    public static void Tick()
    {
        if (_logger == null || _options == null || _faulted)
            return;

        Camera? camera = FindActiveCamera(out int cameraCount);
        var input = new DxrCapabilityInput(
            _options.Enabled,
            SceneManager.GetActiveScene().name == "GameScene",
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Environment.Is64BitProcess,
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12,
            SystemInfo.supportsRayTracing,
            cameraCount,
            camera != null && camera.actualRenderingPath == RenderingPath.DeferredShading);
        DxrCapabilityFailure failure = DxrCapability.Evaluate(input);
        if (failure != DxrCapabilityFailure.None)
        {
            if (_assets != null || _geometryBuilder != null || _frameRenderer != null)
                TearDownSession(false);
            LogCapabilityFailure(failure);
            return;
        }

        _lastFailure = DxrCapabilityFailure.None;
        if (camera == null)
            return;

        try
        {
            EnsureAssets();
            EnsureCamera(camera);
            if (_assets == null || _geometryBuilder == null || _frameRenderer == null)
                return;

            DxrPoint point = ToPoint(camera.transform.position);
            if (!_geometryBuilder.IsBuilding &&
                (!_geometryBuilder.IsReady || RecenterScheduler.ShouldRecenter(
                    point,
                    _options.GeometryRecenterDistance,
                    Time.realtimeSinceStartup)))
            {
                ProbeSuspension.Restore();
                _frameRenderer.Suspend();
                _geometryBuilder.Begin(camera.transform.position, _options, _assets.CaptureShader);
                _readyCenterMarked = false;
            }

            _geometryBuilder.Tick();
            if (_geometryBuilder.IsFaulted)
            {
                Fault("DXR geometry builder entered a faulted state.");
                return;
            }

            if (_geometryBuilder.IsReady)
            {
                if (!_readyCenterMarked)
                {
                    RecenterScheduler.MarkBuilt(ToPoint(_geometryBuilder.BuildCenter), Time.realtimeSinceStartup);
                    _readyCenterMarked = true;
                }

                if (_geometryBuilder.HasGeometry && _options.ReplaceRealtimeProbe)
                    ProbeSuspension.Enforce();
                else
                    ProbeSuspension.Restore();

                if (!_geometryBuilder.HasGeometry)
                    _frameRenderer.Suspend();
            }
            else
            {
                ProbeSuspension.Restore();
                _frameRenderer.Suspend();
            }
        }
        catch (Exception exception)
        {
            Fault($"DXR runtime failed: {exception}");
        }
    }

    public static void PrepareFrame(Camera camera)
    {
        if (_faulted || _options == null || _geometryBuilder == null || _frameRenderer == null || camera != _camera)
            return;

        RayTracingAccelerationStructure? accelerationStructure = _geometryBuilder.AccelerationStructure;
        if (!_geometryBuilder.IsReady || !_geometryBuilder.HasGeometry || accelerationStructure == null)
        {
            _frameRenderer.Suspend();
            return;
        }

        Cubemap? sky = SkyboxManager.Current == null ? null : SkyboxManager.Current.cubemap;
        _frameRenderer.Prepare(camera, _options, accelerationStructure, sky);
    }

    public static void OnOptionsChanged()
    {
        _options?.Normalize();
        TearDownSession(true);
    }

    public static void SceneUnloaded() => TearDownSession(true);

    public static void Shutdown()
    {
        TearDownSession(true);
        _options = null;
        _logger = null;
    }

    private static void EnsureAssets()
    {
        if (_assets != null)
            return;

        _assets = DxrAssets.Load();
        _geometryBuilder = new DxrGeometryBuilder(_logger!);
        _frameRenderer = new DxrFrameRenderer(_assets, _logger!);
        if (_options?.DiagnosticLogging == true)
            _logger!.LogInfo($"DXR AssetBundle loaded with Unity {Application.unityVersion} runtime.");
    }

    private static void EnsureCamera(Camera camera)
    {
        if (_camera == camera)
            return;

        ProbeSuspension.Restore();
        _frameRenderer?.Suspend();
        _geometryBuilder?.Dispose();
        _geometryBuilder = new DxrGeometryBuilder(_logger!);
        RecenterScheduler.Reset();
        _readyCenterMarked = false;
        _camera = camera;
        _frameRenderer!.Attach(camera);
    }

    private static Camera? FindActiveCamera(out int count)
    {
        count = 0;
        Camera? selected = null;
        PlayerManager manager = PlayerManager.Instance;
        if (manager == null)
            return null;

        Consider(manager.cameraPlayer1, ref selected, ref count);
        Consider(manager.cameraPlayer2, ref selected, ref count);
        Consider(manager.cameraPlayer3, ref selected, ref count);
        Consider(manager.cameraPlayer4, ref selected, ref count);
        return selected;
    }

    private static void Consider(Camera camera, ref Camera? selected, ref int count)
    {
        if (camera == null || !camera.enabled || !camera.gameObject.activeInHierarchy)
            return;
        selected = camera;
        count++;
    }

    private static void LogCapabilityFailure(DxrCapabilityFailure failure)
    {
        if (failure == _lastFailure)
            return;
        _lastFailure = failure;

        switch (failure)
        {
            case DxrCapabilityFailure.UnsupportedPlatform:
                _logger?.LogWarning("DXR spike requires 64-bit Windows.");
                break;
            case DxrCapabilityFailure.NotDirect3D12:
                _logger?.LogWarning("DXR spike requires DirectX 12. Add -force-d3d12 to Zeepkist launch options, then restart game.");
                break;
            case DxrCapabilityFailure.RayTracingUnavailable:
                _logger?.LogWarning("Unity reports SystemInfo.supportsRayTracing=false. Check DXR-capable GPU, Windows, and graphics driver support.");
                break;
            case DxrCapabilityFailure.SplitScreen:
                _logger?.LogWarning("DXR spike bypassed: exactly one active player camera is required.");
                break;
            case DxrCapabilityFailure.NotDeferred:
                _logger?.LogWarning("DXR spike bypassed: active camera is not using deferred shading.");
                break;
        }
    }

    private static void Fault(string message)
    {
        _logger?.LogError(message);
        TearDownSession(false);
        _faulted = true;
    }

    private static void TearDownSession(bool clearFault)
    {
        ProbeSuspension.Restore();
        _frameRenderer?.Dispose();
        _frameRenderer = null;
        _geometryBuilder?.Dispose();
        _geometryBuilder = null;
        _assets?.Dispose();
        _assets = null;
        _camera = null;
        RecenterScheduler.Reset();
        _readyCenterMarked = false;
        if (clearFault)
            _faulted = false;
    }

    private static DxrPoint ToPoint(Vector3 value) => new DxrPoint(value.x, value.y, value.z);
}
