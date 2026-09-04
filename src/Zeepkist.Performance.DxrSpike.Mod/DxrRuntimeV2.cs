using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal static class DxrRuntimeV2
{
    private static readonly DxrRecenterScheduler RecenterScheduler = new DxrRecenterScheduler();
    private static readonly DxrProbeTakeover ProbeTakeover = new DxrProbeTakeover();
    private static readonly DxrShadowSuspension ShadowSuspension = new DxrShadowSuspension();
    private static readonly DxrLightCollector LightCollector = new DxrLightCollector();

    private static ManualLogSource? _logger;
    private static DxrOptions? _options;
    private static DxrAssets? _assets;
    private static DxrSceneGeometry? _activeGeometry;
    private static DxrSceneGeometry? _stagingGeometry;
    private static DxrSharedFrameRenderer? _frameRenderer;
    private static DxrHxTakeover? _hxTakeover;
    private static Camera? _camera;
    private static UnityEngine.Object? _lastSubject;
    private static DxrCapabilityFailure _lastFailure = (DxrCapabilityFailure)(-1);
    private static bool _faulted;
    private static bool _geometryInvalidated = true;
    private static bool _hxHooksReady;
    private static int _geometryRevision;
    private static int _stagingRevision;

    public static void Initialize(ManualLogSource logger, DxrOptions options)
    {
        _logger = logger;
        _options = options;
        _hxTakeover = new DxrHxTakeover(logger);
        options.Normalize();
        logger.LogInfo(
            $"DXR spike v0.3.1 loaded (master {(options.Enabled ? "enabled" : "disabled")}). " +
            $"Graphics API={SystemInfo.graphicsDeviceType}; ray tracing={SystemInfo.supportsRayTracing}.");
    }

    public static bool OwnsHxRendering => _hxTakeover?.OwnsRendering == true;
    public static bool OwnsReflectionProbes => ProbeTakeover.IsActive;

    public static void Tick()
    {
        ShadowSuspension.Restore();
        if (_logger == null || _options == null || _faulted)
            return;

        Camera? camera = FindActiveCamera(out int cameraCount);
        PlayerManager currentPlayerManager = PlayerManager.Instance;
        bool sceneReady = SceneManager.GetActiveScene().name == "GameScene" &&
            currentPlayerManager != null &&
            currentPlayerManager.currentMaster != null &&
            currentPlayerManager.currentMaster.everythingLoaded;
        var input = new DxrCapabilityInput(
            _options.Enabled && _options.AnyFeatureEnabled,
            sceneReady,
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Environment.Is64BitProcess,
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12,
            SystemInfo.supportsRayTracing,
            cameraCount,
            camera != null && camera.actualRenderingPath == RenderingPath.DeferredShading);
        DxrCapabilityFailure failure = DxrCapability.Evaluate(input);
        if (failure != DxrCapabilityFailure.None)
        {
            if (_assets != null || _activeGeometry != null || _stagingGeometry != null || _frameRenderer != null)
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
            if (_assets == null || _frameRenderer == null)
                return;

            DxrHxFallbackReason hxFallback = _hxTakeover?.Preflight(
                camera,
                _options.EnableDxrVolumetricLighting,
                true,
                _hxHooksReady) ?? DxrHxFallbackReason.MissingCamera;
            if (hxFallback != DxrHxFallbackReason.None)
            {
                bool owned = _hxTakeover?.OwnsRendering == true;
                _hxTakeover?.Advance(false, false);
                if (owned)
                    _frameRenderer.ResetVolumetricHistory();
            }

            ObserveSubjectChange();
            DxrPoint point = ToPoint(camera.transform.position);
            bool recenter = _activeGeometry != null &&
                RecenterScheduler.ShouldRecenter(point, _options.GeometryRecenterDistance, Time.realtimeSinceStartup);
            if (_stagingGeometry == null && (_activeGeometry == null || _geometryInvalidated || recenter))
                BeginStaging(camera);

            if (_stagingGeometry != null)
            {
                _stagingGeometry.Tick();
                if (_stagingGeometry.IsFaulted)
                {
                    _logger.LogWarning("DXR staging geometry failed; retaining previous acceleration structure.");
                    _stagingGeometry.Dispose();
                    _stagingGeometry = null;
                    if (_activeGeometry == null)
                    {
                        Fault("DXR initial geometry build failed; vanilla rendering restored.");
                        return;
                    }
                    _geometryInvalidated = false;
                    if (_activeGeometry != null)
                    {
                        RecenterScheduler.MarkBuilt(
                            ToPoint(camera.transform.position),
                            Time.realtimeSinceStartup);
                    }
                }
                else if (_stagingGeometry.IsReady)
                {
                    DxrSceneGeometry? previous = _activeGeometry;
                    _activeGeometry = _stagingGeometry;
                    _stagingGeometry = null;
                    previous?.Dispose();
                    RecenterScheduler.MarkBuilt(ToPoint(_activeGeometry.BuildCenter), Time.realtimeSinceStartup);
                    LightCollector.RefreshSceneLights();
                    _frameRenderer.ResetHistory();
                    _geometryInvalidated = _stagingRevision != _geometryRevision;
                }
            }

            UpdateProbeOwnership();
            if (_activeGeometry == null || !_activeGeometry.HasGeometry)
            {
                _frameRenderer.Suspend();
                ShadowSuspension.Restore();
                _hxTakeover?.Advance(false, false);
            }
        }
        catch (Exception exception)
        {
            Fault($"DXR runtime failed: {exception}");
        }
    }

    public static void PrepareFrame(Camera camera)
    {
        if (_faulted || _options == null || _activeGeometry == null || _frameRenderer == null || camera != _camera)
            return;
        Camera? activeCamera = FindActiveCamera(out int activeCameraCount);
        int activeCameraId = activeCamera == null ? 0 : activeCamera.GetInstanceID();
        if (_camera == null || !DxrCameraFramePolicy.IsCurrentCamera(
                _camera.GetInstanceID(),
                camera.GetInstanceID(),
                activeCameraId,
                activeCameraCount))
        {
            _frameRenderer.Suspend();
            ShadowSuspension.Restore();
            _hxTakeover?.Restore();
            return;
        }
        if (!_activeGeometry.IsReady || !_activeGeometry.HasGeometry)
        {
            _frameRenderer.Suspend();
            return;
        }

        try
        {
            UpdateProbeOwnership();
            _activeGeometry.SynchronizeDynamicInstances();
            DxrHxFallbackReason fallback = _hxTakeover?.Preflight(
                camera,
                _options.EnableDxrVolumetricLighting,
                _assets != null,
                _hxHooksReady) ?? DxrHxFallbackReason.MissingCamera;
            DxrLightFrame lights = LightCollector.Collect(camera, _options, _hxTakeover, fallback);
            Cubemap? sky = SkyboxManager.Current == null ? null : SkyboxManager.Current.cubemap;
            try
            {
                _frameRenderer.Prepare(camera, _options, _activeGeometry, lights, sky);
            }
            catch (Exception exception) when (_options.EnableDxrVolumetricLighting && lights.VolumeEnabled)
            {
                _frameRenderer.DisableVolumetrics();
                _hxTakeover?.ReportCustomFailure(exception.GetBaseException().Message);
                ShadowSuspension.Restore();
                return;
            }
            if (_frameRenderer.ShadowOutputReady)
                ShadowSuspension.Enforce(lights);
            else
                ShadowSuspension.Restore();
            bool ownedBefore = _hxTakeover?.OwnsRendering == true;
            _hxTakeover?.Advance(
                _options.EnableDxrVolumetricLighting && lights.VolumeEnabled,
                _frameRenderer.VolumeTakeoverReady);
            if (ownedBefore != (_hxTakeover?.OwnsRendering == true))
                _frameRenderer.ResetVolumetricHistory();
        }
        catch (Exception exception)
        {
            ShadowSuspension.Restore();
            _hxTakeover?.Advance(false, false);
            Fault($"DXR frame preparation failed: {exception}");
        }
    }

    public static void PostRender(Camera camera)
    {
        if (camera == _camera)
            ShadowSuspension.Restore();
    }

    public static void InvalidateGeometry()
    {
        _geometryInvalidated = true;
        _geometryRevision++;
        _frameRenderer?.ResetHistory();
        _hxTakeover?.Invalidate();
    }

    public static void ObserveHxLifecycle(MonoBehaviour component, string methodName)
    {
        if (_hxTakeover?.ObserveLifecycle(component, methodName) == true &&
            component is HxVolumetricLight)
        {
            LightCollector.RefreshSceneLights();
            _frameRenderer?.ResetHistory();
        }
    }

    public static void ObserveSkybox(SkyboxManager manager) => ProbeTakeover.ObserveSkybox(manager);

    public static bool ShouldSuppressProbeRender(ReflectionProbe probe)
        => ProbeTakeover.IsActive && probe != null;

    public static void ActiveCameraChanged(int playerIndex, Camera? camera)
    {
        if (playerIndex != 0 || ReferenceEquals(_camera, camera))
            return;
        _frameRenderer?.Suspend();
        ShadowSuspension.Restore();
        _hxTakeover?.Restore();
        _frameRenderer?.ResetHistory();
        _geometryInvalidated = true;
        _geometryRevision++;
    }

    public static void SetHxHooksReady(bool ready) => _hxHooksReady = ready;

    public static void ObservePerformanceBudget(
        LightLOD lod,
        bool active,
        bool directAllowed,
        bool volumetricAllowed,
        bool shadowAllowed)
        => _hxTakeover?.ObservePerformanceBudget(
            lod,
            active,
            directAllowed,
            volumetricAllowed,
            shadowAllowed);

    public static void OnOptionsChanged()
    {
        _options?.Normalize();
        TearDownSession(true);
    }

    public static void SceneUnloaded() => TearDownSession(true);

    public static void Shutdown()
    {
        TearDownSession(true);
        _hxTakeover?.Dispose();
        _hxTakeover = null;
        _hxHooksReady = false;
        _options = null;
        _logger = null;
    }

    private static void BeginStaging(Camera camera)
    {
        if (_assets == null || _options == null)
            return;
        _stagingGeometry = new DxrSceneGeometry(_logger!);
        _stagingRevision = _geometryRevision;
        _stagingGeometry.Begin(
            camera.transform.position,
            camera,
            _options,
            _assets.CaptureShader,
            _activeGeometry?.SelectedDynamicIds);
    }

    private static void EnsureAssets()
    {
        if (_assets != null)
            return;
        _assets = DxrAssets.Load();
        _frameRenderer = new DxrSharedFrameRenderer(_assets, _logger!);
        if (_options?.DiagnosticLogging == true)
            _logger!.LogInfo($"DXR AssetBundle loaded with Unity {Application.unityVersion} runtime.");
    }

    private static void EnsureCamera(Camera camera)
    {
        if (_camera == camera)
            return;
        ShadowSuspension.Restore();
        _hxTakeover?.Restore();
        _activeGeometry?.Dispose();
        _activeGeometry = null;
        _stagingGeometry?.Dispose();
        _stagingGeometry = null;
        RecenterScheduler.Reset();
        _lastSubject = null;
        _geometryInvalidated = true;
        _geometryRevision++;
        _camera = camera;
        _hxTakeover?.Invalidate();
        _hxTakeover?.ResetFailure();
        _frameRenderer!.ResetVolumetricFailure();
        _frameRenderer!.Attach(camera);
    }

    private static void ObserveSubjectChange()
    {
        UnityEngine.Object? subject = null;
        PlayerManager manager = PlayerManager.Instance;
        GameMaster? master = manager == null ? null : manager.currentMaster;
        if (master != null && master.isPhotoMode && master.flyingCamera != null)
        {
            SpectatorZeepkistTarget target = master.flyingCamera.GetSpectatorTarget();
            subject = target == null ? null : target.ghost;
        }
        if (subject == null && master != null && master.carSetups != null && master.carSetups.Count != 0)
            subject = master.carSetups[0];
        if (!ReferenceEquals(subject, _lastSubject))
        {
            _lastSubject = subject;
            InvalidateGeometry();
        }
    }

    private static void UpdateProbeOwnership()
    {
        if (_assets != null && _frameRenderer != null && _options?.EnableReflections == true)
        {
            ProbeTakeover.Enforce();
        }
        else
        {
            ProbeTakeover.Restore();
        }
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
        ProbeTakeover.Restore();
        ShadowSuspension.Restore();
        _hxTakeover?.Restore();
        _frameRenderer?.Dispose();
        _frameRenderer = null;
        _activeGeometry?.Dispose();
        _activeGeometry = null;
        _stagingGeometry?.Dispose();
        _stagingGeometry = null;
        _assets?.Dispose();
        _assets = null;
        _camera = null;
        _lastSubject = null;
        RecenterScheduler.Reset();
        _geometryInvalidated = true;
        _hxTakeover?.Invalidate();
        if (clearFault)
        {
            _hxTakeover?.ResetFailure();
            _faulted = false;
        }
    }

    private static DxrPoint ToPoint(Vector3 value) => new DxrPoint(value.x, value.y, value.z);
}
