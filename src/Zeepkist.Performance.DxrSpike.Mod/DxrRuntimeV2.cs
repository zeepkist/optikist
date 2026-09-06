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
    private static readonly DxrReflectionEnvironmentTakeover ReflectionEnvironment =
        new DxrReflectionEnvironmentTakeover();
    private static readonly DxrAmbientEnvironmentTakeover AmbientEnvironment =
        new DxrAmbientEnvironmentTakeover();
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
    private static DxrRacerSubjectSignature _lastSubject;
    private static bool _hasLastSubject;
    private static DxrCapabilityFailure _lastFailure = (DxrCapabilityFailure)(-1);
    private static bool _faulted;
    private static bool _geometryInvalidated = true;
    private static bool _hxHooksReady;
    private static bool _cameraGeometryPending;
    private static bool _hasRenderedCameraState;
    private static Vector3 _renderedCameraPosition;
    private static Matrix4x4 _renderedCameraToWorld;
    private static Matrix4x4 _renderedCameraCullingMatrix;
    private static int _renderedCameraId;
    private static int _geometryRevision;
    private static int _stagingRevision;

    public static void Initialize(ManualLogSource logger, DxrOptions options)
    {
        _logger = logger;
        _options = options;
        _hxTakeover = new DxrHxTakeover(logger);
        options.Normalize();
        logger.LogInfo(
            $"DXR spike v0.4.0 loaded (master {(options.Enabled ? "enabled" : "disabled")}). " +
            $"Graphics API={SystemInfo.graphicsDeviceType}; ray tracing={SystemInfo.supportsRayTracing}.");
    }

    public static bool OwnsHxRendering => _hxTakeover?.OwnsRendering == true;
    public static bool OwnsReflectionProbes => ProbeTakeover.IsActive;

    public static void Tick()
    {
        ShadowSuspension.Restore();
        ReflectionEnvironment.Restore();
        AmbientEnvironment.Restore();
        if (_logger == null || _options == null || _faulted)
            return;

        Camera? authorityCamera = FindAuthorityCamera(out int cameraCount, out _);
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
            authorityCamera != null && IsCameraOutputCandidate(authorityCamera));
        DxrCapabilityFailure failure = DxrCapability.Evaluate(input);
        if (failure != DxrCapabilityFailure.None)
        {
            bool transientCameraChange = sceneReady && _options.Enabled && _options.AnyFeatureEnabled &&
                (failure == DxrCapabilityFailure.NoCamera || failure == DxrCapabilityFailure.NotDeferred) &&
                _frameRenderer != null;
            if (transientCameraChange)
            {
                SuspendFrameOutputs();
                LogCapabilityFailure(failure);
                return;
            }
            if (_assets != null || _activeGeometry != null || _stagingGeometry != null || _frameRenderer != null)
                TearDownSession(false);
            LogCapabilityFailure(failure);
            return;
        }

        _lastFailure = DxrCapabilityFailure.None;
        if (authorityCamera == null)
            return;

        try
        {
            EnsureAssets();
            if (_assets == null || _frameRenderer == null || _camera == null)
                return;
            Camera camera = _camera;
            if (!CanRenderCamera(camera))
            {
                SuspendFrameOutputs();
                return;
            }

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
            if (!_hasRenderedCameraState || _renderedCameraId != camera.GetInstanceID())
            {
                SuspendFrameOutputs();
                return;
            }

            DxrPoint point = ToPoint(_renderedCameraPosition);
            bool recenter = _activeGeometry != null &&
                RecenterScheduler.ShouldRecenter(point, _options.GeometryRecenterDistance, Time.realtimeSinceStartup);
            if (_stagingGeometry == null && (_activeGeometry == null || _geometryInvalidated || recenter))
                BeginStaging(_renderedCameraPosition, _renderedCameraCullingMatrix);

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
                    _geometryInvalidated = _cameraGeometryPending;
                    if (_activeGeometry != null)
                    {
                        RecenterScheduler.MarkBuilt(
                            ToPoint(_renderedCameraPosition),
                            Time.realtimeSinceStartup);
                    }
                }
                else if (_stagingGeometry.IsReady)
                {
                    bool currentBuild = _stagingRevision == _geometryRevision;
                    DxrSceneGeometry? previous = _activeGeometry;
                    _activeGeometry = _stagingGeometry;
                    _stagingGeometry = null;
                    previous?.Dispose();
                    RecenterScheduler.MarkBuilt(ToPoint(_activeGeometry.BuildCenter), Time.realtimeSinceStartup);
                    LightCollector.RefreshSceneLights();
                    _frameRenderer.ResetHistory();
                    _geometryInvalidated = !currentBuild;
                    if (currentBuild)
                        _cameraGeometryPending = false;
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

    public static void PreCull(Camera camera)
    {
        if (!CanRenderCamera(camera))
        {
            if (ReferenceEquals(camera, _camera))
                SuspendFrameOutputs();
            return;
        }
        try
        {
            EnsureAssets();
            EnsureCamera(camera);
            if (_activeGeometry?.RefreshMaterials() == true) _frameRenderer?.ResetHistory();
            CaptureRenderedCameraState(camera);
            UpdateProbeOwnership();
            if (_frameRenderer != null) _frameRenderer.ReflectionAmbient = RenderSettings.ambientLight;
            if (_options?.EnableReflections == true)
                ReflectionEnvironment.Begin(camera);
            if (_options?.EnableDxrGlobalIllumination == true &&
                _options.ReplaceAmbientLighting &&
                _frameRenderer?.GlobalIlluminationOutputReady == true)
            {
                AmbientEnvironment.Begin(camera);
            }
        }
        catch (Exception exception)
        {
            ReflectionEnvironment.Restore();
            AmbientEnvironment.Restore();
            Fault($"DXR camera pre-cull failed: {exception}");
        }
    }

    public static void PrepareFrame(Camera camera)
    {
        if (_faulted || _options == null || _activeGeometry == null || _frameRenderer == null || camera != _camera)
            return;
        if (!CanRenderCamera(camera))
        {
            SuspendFrameOutputs();
            return;
        }
        CaptureRenderedCameraState(camera);
        if (!DxrCameraFramePolicy.CanRenderGeometry(
                _cameraGeometryPending,
                _activeGeometry.IsReady,
                _activeGeometry.HasGeometry))
        {
            _frameRenderer.Suspend();
            AmbientEnvironment.Restore(camera);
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
                _frameRenderer.Prepare(
                    camera,
                    _renderedCameraPosition,
                    _renderedCameraToWorld,
                    _options,
                    _activeGeometry,
                    lights,
                    sky);
                if (!_frameRenderer.GlobalIlluminationOutputReady)
                    AmbientEnvironment.Restore(camera);
            }
            catch (Exception exception) when (_options.EnableDxrVolumetricLighting && lights.VolumeEnabled)
            {
                _frameRenderer.DisableVolumetrics();
                _hxTakeover?.ReportCustomFailure(exception.GetBaseException().Message);
                ShadowSuspension.Restore();
                AmbientEnvironment.Restore(camera);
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
        {
            ShadowSuspension.Restore();
            ReflectionEnvironment.Restore(camera);
            AmbientEnvironment.Restore(camera);
        }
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
        if (playerIndex != 0)
            return;
        // Advisory only. Camera callbacks decide frame authority; PlayerManager can lag one frame.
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

    private static void BeginStaging(Vector3 center, Matrix4x4 cullingMatrix)
    {
        if (_assets == null || _options == null)
            return;
        _stagingGeometry = new DxrSceneGeometry(_logger!);
        _stagingRevision = _geometryRevision;
        _stagingGeometry.Begin(
            center,
            cullingMatrix,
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
        ReflectionEnvironment.Restore();
        AmbientEnvironment.Restore();
        _hxTakeover?.Restore();
        _stagingGeometry?.Dispose();
        _stagingGeometry = null;
        RecenterScheduler.Reset();
        _hasRenderedCameraState = false;
        _renderedCameraId = 0;
        _hasLastSubject = false;
        _geometryInvalidated = true;
        _cameraGeometryPending = true;
        _geometryRevision++;
        _camera = camera;
        _hxTakeover?.Invalidate();
        _hxTakeover?.ResetFailure();
        _frameRenderer!.ResetVolumetricFailure();
        _frameRenderer!.Attach(camera);
        if (_options?.DiagnosticLogging == true)
        {
            bool flying = IsFlyingCamera(camera);
            Camera? playerCamera = PlayerManager.Instance == null ? null : PlayerManager.Instance.cameraPlayer1;
            Vector3 position = camera.transform.position;
            _logger?.LogInfo(
                $"DXR camera authority: {camera.name} ({camera.GetInstanceID()}) at " +
                $"({position.x:F2}, {position.y:F2}, {position.z:F2}); flying={flying}; " +
                $"PlayerManager.cameraPlayer1={(playerCamera == null ? 0 : playerCamera.GetInstanceID())}.");
        }
    }

    private static void CaptureRenderedCameraState(Camera camera)
    {
        // Unity projection uses camera-space -Z, unlike Transform's local +Z.
        // Use the rendering camera's inverse view, including any custom view matrix.
        Matrix4x4 cameraToWorld = camera.cameraToWorldMatrix;
        Vector3 viewOrigin = cameraToWorld.MultiplyPoint(Vector3.zero);

        int cameraId = camera.GetInstanceID();
        if (_hasRenderedCameraState && _renderedCameraId == cameraId && _options != null &&
            DxrCameraFramePolicy.IsViewDiscontinuity(
                ToPoint(_renderedCameraPosition),
                ToPoint(viewOrigin),
                _options.GeometryRecenterDistance))
        {
            _geometryInvalidated = true;
            _cameraGeometryPending = true;
            _geometryRevision++;
            RecenterScheduler.Reset();
            _frameRenderer?.ResetHistory();
            if (_options.DiagnosticLogging)
            {
                _logger?.LogInfo(
                    $"DXR rendered view jumped to ({viewOrigin.x:F2}, {viewOrigin.y:F2}, {viewOrigin.z:F2}); " +
                    "camera-centred geometry rebuild made urgent.");
            }
        }

        _renderedCameraPosition = viewOrigin;
        _renderedCameraToWorld = cameraToWorld;
        _renderedCameraCullingMatrix = camera.projectionMatrix * cameraToWorld.inverse;
        _renderedCameraId = cameraId;
        _hasRenderedCameraState = true;
    }

    private static void ObserveSubjectChange()
    {
        DxrRacerSubject subject = DxrRacerSubjectResolver.Resolve();
        if (!_hasLastSubject || subject.Signature != _lastSubject)
        {
            _lastSubject = subject.Signature;
            _hasLastSubject = true;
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

    private static Camera? FindAuthorityCamera(out int count, out bool flyingActive)
    {
        flyingActive = false;
        PlayerManager manager = PlayerManager.Instance;
        count = 0;
        if (manager == null)
            return null;

        GameMaster? master = manager.currentMaster;
        Camera? flyingCamera = null;
        flyingActive = DxrRacerSubjectResolver.TryGetFlyingCamera(master, out _, out flyingCamera);
        Camera? selected = flyingActive ? flyingCamera : ActiveCamera(manager.cameraPlayer1);
        if (selected != null)
            count = 1;
        ConsiderSecondary(manager.cameraPlayer2, selected, ref count);
        ConsiderSecondary(manager.cameraPlayer3, selected, ref count);
        ConsiderSecondary(manager.cameraPlayer4, selected, ref count);
        return selected;
    }

    private static Camera? ActiveCamera(Camera camera)
    {
        if (camera == null || !camera.enabled || !camera.gameObject.activeInHierarchy)
            return null;
        return camera;
    }

    private static void ConsiderSecondary(Camera camera, Camera? selected, ref int count)
    {
        Camera? active = ActiveCamera(camera);
        if (active == null || ReferenceEquals(active, selected))
            return;
        count++;
    }

    private static bool CanRenderCamera(Camera camera)
    {
        if (_logger == null || _options == null || _faulted || !_options.Enabled || !_options.AnyFeatureEnabled)
            return false;
        PlayerManager manager = PlayerManager.Instance;
        if (SceneManager.GetActiveScene().name != "GameScene" || manager == null ||
            manager.currentMaster == null || !manager.currentMaster.everythingLoaded ||
            !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !Environment.Is64BitProcess ||
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 || !SystemInfo.supportsRayTracing)
        {
            return false;
        }
        Camera? authority = FindAuthorityCamera(out int count, out _);
        int callbackId = camera.GetInstanceID();
        int resolvedAuthorityId = authority == null ? 0 : authority.GetInstanceID();
        bool activeFlyingCallback = callbackId != resolvedAuthorityId &&
            camera.GetComponent<FlyingCameraScript>() != null;
        int authorityId = DxrCameraFramePolicy.SelectCallbackAuthority(
            resolvedAuthorityId,
            callbackId,
            activeFlyingCallback);
        return DxrCameraFramePolicy.IsGameplayOutputCamera(
            camera.enabled,
            camera.gameObject.activeInHierarchy,
            camera.cameraType == CameraType.Game,
            camera.targetDisplay == 0,
            camera.targetTexture != null,
            camera.actualRenderingPath == RenderingPath.DeferredShading,
            callbackId,
            authorityId,
            count);
    }

    private static bool IsCameraOutputCandidate(Camera camera)
        => camera.enabled &&
           camera.gameObject.activeInHierarchy &&
           camera.cameraType == CameraType.Game &&
           camera.targetDisplay == 0 &&
           camera.targetTexture == null &&
           camera.actualRenderingPath == RenderingPath.DeferredShading;

    private static bool IsFlyingCamera(Camera camera)
    {
        PlayerManager manager = PlayerManager.Instance;
        Camera? flyingCamera;
        return manager != null &&
            DxrRacerSubjectResolver.TryGetFlyingCamera(manager.currentMaster, out _, out flyingCamera) &&
            ReferenceEquals(camera, flyingCamera);
    }

    private static void SuspendFrameOutputs()
    {
        _frameRenderer?.Suspend();
        ProbeTakeover.Restore();
        ShadowSuspension.Restore();
        ReflectionEnvironment.Restore();
        AmbientEnvironment.Restore();
        _hxTakeover?.Restore();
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
        ReflectionEnvironment.Restore();
        AmbientEnvironment.Restore();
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
        _hasLastSubject = false;
        _cameraGeometryPending = false;
        _hasRenderedCameraState = false;
        _renderedCameraPosition = default;
        _renderedCameraToWorld = default;
        _renderedCameraCullingMatrix = default;
        _renderedCameraId = 0;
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
