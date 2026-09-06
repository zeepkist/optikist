using System;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrSharedFrameRenderer : IDisposable
{
    private const string CapturePass = "ZeepCentraalDxrCapture";
    private const string ReflectionRayGeneration = "DxrReflectionsRaygen";
    private const string ShadowRayGeneration = "DxrShadowsRaygen";
    private const string VolumetricRayGeneration = "DxrVolumetricsRaygen";
    private const string DdgiRayGeneration = "DxrDdgiRaygen";

    private static readonly int OriginalFrameId = Shader.PropertyToID("_ZeepCentraalDxrOriginalFrame");

    private readonly ManualLogSource _logger;
    private readonly RayTracingShader _rayTracingShader;
    private readonly ComputeShader _volumetricResolveShader;
    private readonly int _volumetricResolveKernel;
    private readonly int _noiseCopyKernel;
    private readonly ComputeShader _ddgiUpdateShader;
    private readonly int _ddgiIrradianceKernel;
    private readonly int _ddgiDistanceKernel;
    private readonly int _ddgiClearScrolledKernel;
    private readonly Material _compositeMaterial;
    private readonly CommandBuffer _preLighting = new CommandBuffer { name = "ZeepCentraal DXR Pre-Lighting" };
    private readonly CommandBuffer _composite = new CommandBuffer { name = "ZeepCentraal DXR Composite" };
    private readonly Cubemap _fallbackSky;
    private readonly Texture3D _fallbackNoise;
    private readonly ComputeBuffer _shadowLightBuffer;
    private readonly ComputeBuffer _volumeLightBuffer;
    private readonly ComputeBuffer _atmosphereBuffer;
    private readonly ComputeBuffer _directionalLightBuffer;
    private readonly ComputeBuffer _giLightBuffer;
    private readonly Texture2DArray _shadowCookieAtlas;
    private readonly Texture2DArray _volumeCookieAtlas;
    private readonly Texture2DArray _volumeFalloffAtlas;
    private readonly RenderTexture _atlasStaging;
    private readonly RenderTexture _volumeNoiseAtlas;
    private readonly CommandBuffer _noiseCopy = new CommandBuffer { name = "ZeepCentraal DXR Noise Atlas" };
    private readonly int[] _shadowCookieIds = CreateIdArray(DxrLightFrame.MaximumShadowLights);
    private readonly int[] _volumeCookieIds = CreateIdArray(DxrLightFrame.MaximumVolumetricLights);
    private readonly int[] _volumeFalloffIds = CreateIdArray(DxrLightFrame.MaximumVolumetricLights);
    private readonly int[] _volumeNoiseIds = CreateIdArray(DxrLightFrame.MaximumVolumetricLights + 2);

    private Camera? _camera;
    private RenderTexture? _reflection;
    private RenderTexture? _reflectionMetadata;
    private RenderTexture? _reflectionNormal;
    private readonly RenderTexture?[] _reflectionHistory = new RenderTexture?[2];
    private readonly RenderTexture?[] _reflectionHistoryMeta = new RenderTexture?[2];
    private readonly RenderTexture?[] _reflectionHistoryNormal = new RenderTexture?[2];
    private bool _reflectionHistoryValid;
    private readonly int _reflectionResolveKernel;
    private readonly RenderTexture?[] _shadowSun = new RenderTexture?[2];
    private readonly RenderTexture?[] _shadowLocal = new RenderTexture?[2];
    private readonly RenderTexture?[] _volume = new RenderTexture?[2];
    private readonly RenderTexture?[] _volumeDepth = new RenderTexture?[2];
    private readonly RenderTexture?[] _volumeSurface = new RenderTexture?[2];
    private readonly RenderTexture?[] _volumeNormal = new RenderTexture?[2];
    private RenderTexture? _volumeRaw;
    private RenderTexture? _volumeRawDepth;
    private RenderTexture? _volumeDiagnostics;
    private ComputeBuffer? _giRayBuffer;
    private readonly RenderTexture?[] _giIrradiance = new RenderTexture?[2];
    private readonly RenderTexture?[] _giDistance = new RenderTexture?[2];
    private readonly DxrDdgiUpdateScheduler _giScheduler = new DxrDdgiUpdateScheduler();
    private DxrDdgiLayout _giLayout;
    private DxrPoint _giOrigin;
    private bool _hasGiOrigin;
    private Vector3Int _giScrollOffset;
    private Vector3Int _pendingGiScrollDelta;
    private bool _addedDepthMode;
    private bool _shadowHistoryValid;
    private bool _volumeHistoryValid;
    private bool _volumeHasOutput;
    private int _frameIndex;
    private bool _hasPreviousCamera;
    private Matrix4x4 _previousViewProjection;
    private Vector4 _currentClipToUv;
    private Vector4 _previousClipToUv;
    private Matrix4x4 _previousProjection;
    private int _previousCameraId;
    private Vector3 _previousCameraPosition;
    private Quaternion _previousCameraRotation;
    private bool _hasLightStateHash;
    private bool _volumeFaulted;
    private int _lastLightStateHash;
    private int _lastSkyInstanceId;

    public DxrSharedFrameRenderer(DxrAssets assets, ManualLogSource logger)
    {
        _logger = logger;
        _rayTracingShader = assets.RayTracingShader;
        _volumetricResolveShader = assets.VolumetricResolveShader;
        _reflectionResolveKernel = _volumetricResolveShader.FindKernel("ResolveReflections");
        _volumetricResolveKernel = _volumetricResolveShader.FindKernel("ResolveVolumetrics");
        _noiseCopyKernel = _volumetricResolveShader.FindKernel("CopyNoiseVolume");
        _ddgiUpdateShader = assets.DdgiUpdateShader;
        _ddgiIrradianceKernel = _ddgiUpdateShader.FindKernel("UpdateIrradiance");
        _ddgiDistanceKernel = _ddgiUpdateShader.FindKernel("UpdateDistance");
        _ddgiClearScrolledKernel = _ddgiUpdateShader.FindKernel("ClearScrolledProbes");
        _compositeMaterial = new Material(assets.CompositeShader)
        {
            name = "[ZeepCentraal DXR] Composite",
            hideFlags = HideFlags.HideAndDontSave,
        };
        _fallbackSky = CreateFallbackSky();
        _fallbackNoise = CreateFallbackNoise();
        _shadowLightBuffer = new ComputeBuffer(
            DxrLightFrame.MaximumShadowLights,
            DxrGpuShadowLight.Stride,
            ComputeBufferType.Structured);
        _volumeLightBuffer = new ComputeBuffer(
            DxrLightFrame.MaximumVolumetricLights,
            DxrGpuVolumeLight.Stride,
            ComputeBufferType.Structured);
        _atmosphereBuffer = new ComputeBuffer(1, DxrGpuAtmosphere.Stride, ComputeBufferType.Structured);
        _directionalLightBuffer = new ComputeBuffer(1, DxrGpuDirectionalLight.Stride, ComputeBufferType.Structured);
        _giLightBuffer = new ComputeBuffer(
            DxrLightFrame.MaximumGiLights,
            DxrGpuGiLight.Stride,
            ComputeBufferType.Structured);
        _shadowCookieAtlas = CreateAtlas("Shadow Cookies", DxrLightFrame.MaximumShadowLights);
        _volumeCookieAtlas = CreateAtlas("Volume Cookies", DxrLightFrame.MaximumVolumetricLights);
        _volumeFalloffAtlas = CreateAtlas("Volume Falloff", DxrLightFrame.MaximumVolumetricLights);
        _atlasStaging = CreateAtlasStaging();
        _volumeNoiseAtlas = CreateNoiseAtlas();
    }

    public bool ShadowOutputReady { get; private set; }
    public bool VolumeOutputReady { get; private set; }
    public bool VolumeTakeoverReady { get; private set; }
    public bool GlobalIlluminationOutputReady { get; private set; }
    public Color ReflectionAmbient { get; set; }

    public void Attach(Camera camera)
    {
        if (_camera == camera)
            return;
        DetachCamera();
        _camera = camera;
        _addedDepthMode = (camera.depthTextureMode & DepthTextureMode.Depth) == 0;
        camera.depthTextureMode |= DepthTextureMode.Depth;
        // Deferred depth is resolved AFTER AfterGBuffer; consume it before lighting.
        camera.AddCommandBuffer(CameraEvent.BeforeLighting, _preLighting);
        camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _composite);
    }

    public void Prepare(
        Camera camera,
        Vector3 cameraPosition,
        Matrix4x4 cameraToWorld,
        DxrOptions options,
        DxrSceneGeometry geometry,
        DxrLightFrame lights,
        Cubemap? skyCubemap)
    {
        RayTracingAccelerationStructure? accelerationStructure = geometry.AccelerationStructure;
        if (_camera != camera || accelerationStructure == null)
        {
            Suspend();
            return;
        }

        int sourceWidth = Math.Max(1, camera.pixelWidth);
        int sourceHeight = Math.Max(1, camera.pixelHeight);
        int capturedFrame = Time.frameCount;
        if (_camera == null || !DxrCameraFramePolicy.IsCurrentFrame(
                capturedFrame,
                Time.frameCount,
                sourceWidth,
                sourceHeight,
                Math.Max(1, camera.pixelWidth),
                Math.Max(1, camera.pixelHeight)))
        {
            Suspend();
            return;
        }
        EnsureTargets(sourceWidth, sourceHeight, options);
        EnsureGlobalIlluminationTargets(options, cameraPosition);
        UploadLightBuffers(lights);
        int skyInstanceId = skyCubemap == null ? 0 : skyCubemap.GetInstanceID();
        if (!_hasLightStateHash || _lastLightStateHash != lights.StateHash || _lastSkyInstanceId != skyInstanceId)
        {
            ResetTemporalHistory();
            _lastLightStateHash = lights.StateHash;
            _lastSkyInstanceId = skyInstanceId;
            _hasLightStateHash = true;
        }
        // Sampled Unity depth/G-buffer UVs use camera viewport coordinates. Do not
        // apply the render-target projection flip again during reconstruction.
        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false);
        Matrix4x4 cameraInverseProjection = gpuProjection.inverse;
        float projectionFlip = -1f; // Shader multiplies clip Y by -projectionFlip: identity.
        Matrix4x4 currentViewProjection = gpuProjection * cameraToWorld.inverse;
        Vector4 currentUvToClip = new Vector4(2f, 2f, -1f, -1f);
        _currentClipToUv = new Vector4(
            1f / currentUvToClip.x,
            1f / currentUvToClip.y,
            -currentUvToClip.z / currentUvToClip.x,
            -currentUvToClip.w / currentUvToClip.y);
        bool cameraChanged = _hasPreviousCamera && _previousCameraId != camera.GetInstanceID();
        bool projectionChanged = _hasPreviousCamera && _previousProjection != camera.projectionMatrix;
        if (_hasPreviousCamera && DxrHistoryPolicy.ShouldReset(
                cameraChanged, false, projectionChanged, false, false,
                (cameraPosition - _previousCameraPosition).sqrMagnitude,
                4f,
                Quaternion.Angle(camera.transform.rotation, _previousCameraRotation),
                25f))
        {
            ResetTemporalHistory();
        }
        int currentHistory = _frameIndex & 1;
        int previousHistory = 1 - currentHistory;

        ShadowOutputReady = (options.EnableDxrSunShadows && lights.Sun != null) ||
            (options.EnableDxrLocalShadows && lights.ShadowLightCount != 0);
        VolumeOutputReady = options.EnableDxrVolumetricLighting && lights.VolumeEnabled && !_volumeFaulted;
        VolumeTakeoverReady = VolumeOutputReady && _volumeHasOutput;

        BuildPreLighting(
            camera, cameraPosition, cameraToWorld, cameraInverseProjection, projectionFlip,
            options, geometry, lights, accelerationStructure, skyCubemap,
            sourceWidth, sourceHeight, currentHistory, previousHistory);
        BuildComposite(
            camera, cameraPosition, cameraToWorld, cameraInverseProjection, projectionFlip,
            options, lights, accelerationStructure,
            skyCubemap, sourceWidth, sourceHeight, currentHistory, previousHistory);

        _reflectionHistoryValid = options.EnableReflections;
        _shadowHistoryValid |= ShadowOutputReady;
        _volumeHistoryValid |= VolumeOutputReady;
        _volumeHasOutput |= VolumeOutputReady;
        _previousViewProjection = currentViewProjection;
        _previousClipToUv = _currentClipToUv;
        _previousProjection = camera.projectionMatrix;
        _previousCameraId = camera.GetInstanceID();
        _previousCameraPosition = cameraPosition;
        _previousCameraRotation = camera.transform.rotation;
        _hasPreviousCamera = true;
        _frameIndex++;
    }

    public void ResetHistory()
    {
        ResetTemporalHistory();
        ResetGlobalIllumination();
    }

    private void ResetTemporalHistory()
    {
        _reflectionHistoryValid = false;
        _shadowHistoryValid = false;
        _volumeHistoryValid = false;
        _hasPreviousCamera = false;
    }

    public void Suspend()
    {
        _preLighting.Clear();
        _composite.Clear();
        ShadowOutputReady = false;
        VolumeOutputReady = false;
        VolumeTakeoverReady = false;
        GlobalIlluminationOutputReady = false;
        _giScheduler.Reset();
    }

    public void DisableVolumetrics()
    {
        _volumeFaulted = true;
        _volumeHistoryValid = false;
        _volumeHasOutput = false;
        VolumeOutputReady = false;
        VolumeTakeoverReady = false;
        _preLighting.Clear();
        _composite.Clear();
    }

    public void ResetVolumetricFailure() => _volumeFaulted = false;

    public void ResetVolumetricHistory() => _volumeHistoryValid = false;

    public void Dispose()
    {
        DetachCamera();
        ReleaseTargets();
        _preLighting.Release();
        _composite.Release();
        UnityEngine.Object.Destroy(_compositeMaterial);
        UnityEngine.Object.Destroy(_fallbackSky);
        UnityEngine.Object.Destroy(_fallbackNoise);
        _shadowLightBuffer.Release();
        _volumeLightBuffer.Release();
        _atmosphereBuffer.Release();
        _directionalLightBuffer.Release();
        _giLightBuffer.Release();
        _giRayBuffer?.Release();
        _giRayBuffer = null;
        UnityEngine.Object.Destroy(_shadowCookieAtlas);
        UnityEngine.Object.Destroy(_volumeCookieAtlas);
        UnityEngine.Object.Destroy(_volumeFalloffAtlas);
        _atlasStaging.Release();
        UnityEngine.Object.Destroy(_atlasStaging);
        _volumeNoiseAtlas.Release();
        UnityEngine.Object.Destroy(_volumeNoiseAtlas);
        _noiseCopy.Release();
    }

    private void BuildPreLighting(
        Camera camera,
        Vector3 cameraPosition,
        Matrix4x4 cameraToWorld,
        Matrix4x4 cameraInverseProjection,
        float projectionFlip,
        DxrOptions options,
        DxrSceneGeometry geometry,
        DxrLightFrame lights,
        RayTracingAccelerationStructure accelerationStructure,
        Cubemap? skyCubemap,
        int sourceWidth,
        int sourceHeight,
        int currentHistory,
        int previousHistory)
    {
        _preLighting.Clear();
        _preLighting.BeginSample("ZeepCentraal DXR Acceleration Structure Update");
        if (geometry.HasDynamicGeometry)
            _preLighting.BuildRayTracingAccelerationStructure(accelerationStructure);
        _preLighting.EndSample("ZeepCentraal DXR Acceleration Structure Update");

        bool shadows = (options.EnableDxrSunShadows && lights.Sun != null) ||
            (options.EnableDxrLocalShadows && lights.ShadowLightCount != 0);
        if (shadows && _shadowSun[currentHistory] != null && _shadowLocal[currentHistory] != null)
        {
            RenderTexture outputSun = _shadowSun[currentHistory]!;
            RenderTexture outputLocal = _shadowLocal[currentHistory]!;
            _preLighting.BeginSample("ZeepCentraal DXR Shadow Dispatch");
            SetCommonRayParameters(
                _preLighting, accelerationStructure, cameraPosition, cameraToWorld,
                cameraInverseProjection, projectionFlip, sourceWidth, sourceHeight, skyCubemap);
            SetLightRayParameters(_preLighting, lights, options);
            _preLighting.SetRayTracingTextureParam(_rayTracingShader, "_ShadowSunOutput", outputSun);
            _preLighting.SetRayTracingTextureParam(_rayTracingShader, "_ShadowLocalOutput", outputLocal);
            int shadowGroups = Math.Max(1, (lights.ShadowLightCount + 3) / 4);
            _preLighting.SetRayTracingVectorParam(
                _rayTracingShader,
                "_ShadowBaseSize",
                new Vector4(outputSun.width, outputSun.height, 1f / outputSun.width, 1f / outputSun.height));
            _preLighting.SetRayTracingIntParam(_rayTracingShader, "_ShadowGroupCount", shadowGroups);
            _preLighting.SetRayTracingTextureParam(
                _rayTracingShader,
                "_PreviousShadowSun",
                _shadowSun[previousHistory] ?? outputSun);
            _preLighting.SetRayTracingTextureParam(
                _rayTracingShader,
                "_PreviousShadowLocal",
                _shadowLocal[previousHistory] ?? outputLocal);
            _preLighting.SetRayTracingIntParam(
                _rayTracingShader, "_ShadowHistoryValid", _shadowHistoryValid ? 1 : 0);
            _preLighting.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex);
            _preLighting.DispatchRays(
                _rayTracingShader,
                ShadowRayGeneration,
                (uint)(outputSun.width * shadowGroups),
                (uint)outputSun.height,
                1,
                camera);
            _preLighting.EndSample("ZeepCentraal DXR Shadow Dispatch");
        }

        RenderTexture? currentIrradiance = _giIrradiance[currentHistory];
        RenderTexture? previousIrradiance = _giIrradiance[previousHistory];
        RenderTexture? currentDistance = _giDistance[currentHistory];
        RenderTexture? previousDistance = _giDistance[previousHistory];
        if (!options.EnableDxrGlobalIllumination || _giRayBuffer == null ||
            currentIrradiance == null || previousIrradiance == null ||
            currentDistance == null || previousDistance == null)
        {
            return;
        }

        ApplyPendingGiScroll();
        DxrDdgiBatch batch = _giScheduler.Next(_giLayout.TotalProbes, _giLayout.ProbesPerFrame);
        _preLighting.BeginSample("ZeepCentraal RTXGI DDGI Update");
        _preLighting.CopyTexture(previousIrradiance, currentIrradiance);
        _preLighting.CopyTexture(previousDistance, currentDistance);
        SetCommonRayParameters(
            _preLighting, accelerationStructure, cameraPosition, cameraToWorld,
            cameraInverseProjection, projectionFlip, sourceWidth, sourceHeight, skyCubemap);
        SetLightRayParameters(_preLighting, lights, options);
        SetDdgiRayParameters(_preLighting, options, batch);
        _preLighting.SetRayTracingFloatParam(_rayTracingShader, "_MaxRayDistance", options.GiMaxRayDistance);
        _preLighting.SetRayTracingBufferParam(_rayTracingShader, "_DxrGiRayBuffer", _giRayBuffer);
        _preLighting.DispatchRays(
            _rayTracingShader,
            DdgiRayGeneration,
            (uint)_giLayout.RaysPerProbe,
            (uint)batch.ProbeCount,
            1,
            camera);

        SetDdgiComputeParameters(options, batch, currentIrradiance, currentDistance);
        _preLighting.DispatchCompute(
            _ddgiUpdateShader, _ddgiIrradianceKernel, batch.ProbeCount, 1, 1);
        _preLighting.DispatchCompute(
            _ddgiUpdateShader, _ddgiDistanceKernel, batch.ProbeCount, 1, 1);
        _preLighting.EndSample("ZeepCentraal RTXGI DDGI Update");
        if (batch.CompletesFirstSweep)
            GlobalIlluminationOutputReady = true;
    }

    private void BuildComposite(
        Camera camera,
        Vector3 cameraPosition,
        Matrix4x4 cameraToWorld,
        Matrix4x4 cameraInverseProjection,
        float projectionFlip,
        DxrOptions options,
        DxrLightFrame lights,
        RayTracingAccelerationStructure accelerationStructure,
        Cubemap? skyCubemap,
        int sourceWidth,
        int sourceHeight,
        int currentHistory,
        int previousHistory)
    {
        _composite.Clear();
        SetCommonRayParameters(
            _composite, accelerationStructure, cameraPosition, cameraToWorld,
            cameraInverseProjection, projectionFlip, sourceWidth, sourceHeight, skyCubemap);
        SetLightRayParameters(_composite, lights, options);

        if (options.EnableReflections && _reflection != null && _reflectionMetadata != null)
        {
            _composite.BeginSample("ZeepCentraal DXR Reflection Dispatch");
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_Output", _reflection);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_OutputMetadata", _reflectionMetadata);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_OutputNormalRoughness", _reflectionNormal);
            _composite.SetRayTracingFloatParam(_rayTracingShader, "_DxrCameraNear", camera.nearClipPlane);
            Light? reflectionSun = SkyboxManager.Current == null ? null : SkyboxManager.Current.sun;
            Color reflectionSunColor = reflectionSun != null && reflectionSun.enabled
                ? reflectionSun.color * reflectionSun.intensity : Color.black;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear && reflectionSun != null && reflectionSun.enabled)
                reflectionSunColor = reflectionSun.color.linear * reflectionSun.intensity;
            Vector3 reflectionDirection = reflectionSun == null ? Vector3.up : -reflectionSun.transform.forward;
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_ReflectionSunDirection",
                new Vector4(reflectionDirection.x, reflectionDirection.y, reflectionDirection.z, 0));
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_ReflectionSunColor",
                new Vector4(reflectionSunColor.r, reflectionSunColor.g, reflectionSunColor.b,
                    reflectionSun != null && reflectionSun.shadows != LightShadows.None ? 1 : 0));
            Color reflectionAmbient = ReflectionAmbient;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) reflectionAmbient = reflectionAmbient.linear;
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_ReflectionAmbient", reflectionAmbient);

            _composite.SetRayTracingFloatParam(_rayTracingShader, "_MaxRayDistance", options.MaxRayDistance);
            _composite.SetRayTracingFloatParam(_rayTracingShader, "_SmoothnessThreshold", options.SmoothnessThreshold);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_ReflectionLightCount", Math.Min(lights.GiLightCount, 8));
            _composite.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex);
            _composite.DispatchRays(
                _rayTracingShader,
                ReflectionRayGeneration,
                (uint)_reflection.width,
                (uint)_reflection.height,
                1,
                camera);
            _composite.EndSample("ZeepCentraal DXR Reflection Dispatch");
            _composite.BeginSample("ZeepCentraal DXR Reflection Resolve");
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionRaw", _reflection);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionRawMeta", _reflectionMetadata);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionRawNormal", _reflectionNormal);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionPrevious", _reflectionHistory[previousHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionPreviousMeta", _reflectionHistoryMeta[previousHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionPreviousNormal", _reflectionHistoryNormal[previousHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionResolved", _reflectionHistory[currentHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionResolvedMeta", _reflectionHistoryMeta[currentHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _reflectionResolveKernel, "_DxrReflectionResolvedNormal", _reflectionHistoryNormal[currentHistory]);
            _composite.SetComputeVectorParam(_volumetricResolveShader, "_DxrReflectionSize", new Vector4(_reflection.width, _reflection.height, 0, 0));
            _composite.SetComputeMatrixParam(_volumetricResolveShader, "_DxrPreviousViewProjection", _previousViewProjection);
            _composite.SetComputeVectorParam(_volumetricResolveShader, "_DxrPreviousClipToUv", _previousClipToUv);
            _composite.SetComputeMatrixParam(_volumetricResolveShader, "_DxrCameraToWorld", cameraToWorld);
            _composite.SetComputeMatrixParam(_volumetricResolveShader, "_DxrCameraInvProjection", cameraInverseProjection);
            _composite.SetComputeFloatParam(_volumetricResolveShader, "_DxrProjectionFlip", projectionFlip);
            _composite.SetComputeIntParam(_volumetricResolveShader, "_DxrReflectionHistoryValid", _reflectionHistoryValid ? 1 : 0);
            _composite.DispatchCompute(_volumetricResolveShader, _reflectionResolveKernel, (_reflection.width+7)/8, (_reflection.height+7)/8, 1);
            _composite.EndSample("ZeepCentraal DXR Reflection Resolve");
        }

        RenderTexture? currentVolume = _volume[currentHistory];
        RenderTexture? currentVolumeDepth = _volumeDepth[currentHistory];
        if (options.EnableDxrVolumetricLighting && lights.VolumeEnabled && !_volumeFaulted &&
            currentVolume != null && currentVolumeDepth != null &&
            _volumeRaw != null && _volumeRawDepth != null && _volumeDiagnostics != null)
        {
            _composite.BeginSample("ZeepCentraal DXR Volumetric Dispatch");
            // Bind this dispatch independently of whether reflections ran first.
            SetCommonRayParameters(
                _composite, accelerationStructure, cameraPosition, cameraToWorld,
                cameraInverseProjection, projectionFlip, sourceWidth, sourceHeight, skyCubemap);
            SetLightRayParameters(_composite, lights, options);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_VolumeOutput", _volumeRaw);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_VolumeDepthOutput", _volumeRawDepth);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_VolumeDiagnosticsOutput", _volumeDiagnostics);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_VolumeHistoryValid", 0);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex);
            _composite.DispatchRays(
                _rayTracingShader,
                VolumetricRayGeneration,
                (uint)_volumeRaw.width,
                (uint)_volumeRaw.height,
                1,
                camera);

            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrVolumeRaw", _volumeRaw);
            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrVolumeRawDepth", _volumeRawDepth);
            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrPreviousVolume",
                _volume[previousHistory] ?? currentVolume);
            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrPreviousVolumeSurface", _volumeSurface[previousHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _volumetricResolveKernel,
                "_DxrPreviousVolumeNormal", _volumeNormal[previousHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _volumetricResolveKernel,
                "_DxrResolvedVolumeSurface", _volumeSurface[currentHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _volumetricResolveKernel,
                "_DxrResolvedVolumeNormal", _volumeNormal[currentHistory]);
            _composite.SetComputeTextureParam(_volumetricResolveShader, _volumetricResolveKernel,
                "_DxrVolumeNormals", BuiltinRenderTextureType.GBuffer2);
            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrResolvedVolume", currentVolume);
            _composite.SetComputeTextureParam(
                _volumetricResolveShader, _volumetricResolveKernel, "_DxrResolvedVolumeDepth", currentVolumeDepth);
            _composite.SetComputeVectorParam(
                _volumetricResolveShader, "_DxrVolumeSize",
                new Vector4(currentVolume.width, currentVolume.height, 1f / currentVolume.width, 1f / currentVolume.height));
            _composite.SetComputeVectorParam(
                _volumetricResolveShader, "_DxrSourceSize",
                new Vector4(sourceWidth, sourceHeight, 1f / sourceWidth, 1f / sourceHeight));
            _composite.SetComputeVectorParam(_volumetricResolveShader, "_DxrVolumeTemporal", lights.VolumeTemporal);
            _composite.SetComputeVectorParam(_volumetricResolveShader, "_DxrVolumeResolve", lights.VolumeResolve);
            _composite.SetComputeVectorParam(_volumetricResolveShader, "_DxrVolumeBlur", lights.VolumeBlur);
            _composite.SetComputeVectorParam(
                _volumetricResolveShader,
                "_DxrPreviousClipToUv",
                _hasPreviousCamera ? _previousClipToUv : _currentClipToUv);
            _composite.SetComputeMatrixParam(
                _volumetricResolveShader, "_DxrPreviousViewProjection",
                _hasPreviousCamera ? _previousViewProjection : Matrix4x4.identity);
            _composite.SetComputeMatrixParam(
                _volumetricResolveShader, "_DxrCameraToWorld", cameraToWorld);
            _composite.SetComputeMatrixParam(
                _volumetricResolveShader, "_DxrCameraInvProjection", cameraInverseProjection);
            _composite.SetComputeFloatParam(
                _volumetricResolveShader, "_DxrProjectionFlip", projectionFlip);
            _composite.SetComputeIntParam(
                _volumetricResolveShader, "_DxrVolumeHistoryValid", _volumeHistoryValid ? 1 : 0);
            _composite.DispatchCompute(
                _volumetricResolveShader,
                _volumetricResolveKernel,
                (currentVolume.width + 7) / 8,
                (currentVolume.height + 7) / 8,
                1);
            _composite.EndSample("ZeepCentraal DXR Volumetric Dispatch");
        }

        ConfigureCompositeMaterial(
            options,
            lights,
            currentHistory,
            cameraPosition,
            cameraToWorld,
            cameraInverseProjection,
            projectionFlip,
            sourceWidth,
            sourceHeight);
        _composite.BeginSample("ZeepCentraal DXR Composite");
        _composite.GetTemporaryRT(
            OriginalFrameId, sourceWidth, sourceHeight, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        _composite.Blit(BuiltinRenderTextureType.CameraTarget, OriginalFrameId);
        _composite.Blit(OriginalFrameId, BuiltinRenderTextureType.CameraTarget, _compositeMaterial, 0);
        _composite.ReleaseTemporaryRT(OriginalFrameId);
        _composite.EndSample("ZeepCentraal DXR Composite");
    }

    private void SetCommonRayParameters(
        CommandBuffer command,
        RayTracingAccelerationStructure accelerationStructure,
        Vector3 cameraPosition,
        Matrix4x4 cameraToWorld,
        Matrix4x4 cameraInverseProjection,
        float projectionFlip,
        int sourceWidth,
        int sourceHeight,
        Cubemap? skyCubemap)
    {
        command.SetRayTracingShaderPass(_rayTracingShader, CapturePass);
        command.SetRayTracingAccelerationStructure(_rayTracingShader, "_AccelerationStructure", accelerationStructure);
        // Miss shaders share the sky binding, including shadow/volume ray generations.
        command.SetRayTracingTextureParam(
            _rayTracingShader, "_SkyCubemap", skyCubemap != null ? skyCubemap : _fallbackSky);
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrCameraOrigin",
            new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, 1f));
        command.SetRayTracingMatrixParam(_rayTracingShader, "_DxrCameraToWorld", cameraToWorld);
        command.SetRayTracingMatrixParam(
            _rayTracingShader, "_DxrCameraInvProjection", cameraInverseProjection);
        command.SetRayTracingFloatParam(_rayTracingShader, "_DxrProjectionFlip", projectionFlip);
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraDepthTexture",
            new RenderTargetIdentifier(BuiltinRenderTextureType.ResolvedDepth));
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraGBufferTexture0",
            new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer0));
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraGBufferTexture1",
            new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer1));
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraGBufferTexture2",
            new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer2));
        command.SetRayTracingMatrixParam(
            _rayTracingShader,
            "_DxrPreviousViewProjection",
            _hasPreviousCamera ? _previousViewProjection : Matrix4x4.identity);
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrSourceSize",
            new Vector4(sourceWidth, sourceHeight, 1f / sourceWidth, 1f / sourceHeight));
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrPreviousClipToUv",
            _hasPreviousCamera ? _previousClipToUv : _currentClipToUv);
    }

    private void SetLightRayParameters(CommandBuffer command, DxrLightFrame lights, DxrOptions options)
    {
        command.SetRayTracingFloatParam(_rayTracingShader, "_DxrCameraNear", _camera == null ? .3f : _camera.nearClipPlane);
        command.SetRayTracingBufferParam(_rayTracingShader, "_DxrShadowLights", _shadowLightBuffer);
        command.SetRayTracingBufferParam(_rayTracingShader, "_DxrVolumeLights", _volumeLightBuffer);
        command.SetRayTracingBufferParam(_rayTracingShader, "_DxrAtmosphere", _atmosphereBuffer);
        command.SetRayTracingBufferParam(_rayTracingShader, "_DxrDirectionalLights", _directionalLightBuffer);
        command.SetRayTracingBufferParam(_rayTracingShader, "_DxrGiLights", _giLightBuffer);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrSunDirection", lights.SunDirection);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrSunColor", lights.SunColor);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrVolumeSunDirection", lights.VolumeSunDirection);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrVolumeSunColor", lights.VolumeSunColor);
        command.SetRayTracingFloatParam(_rayTracingShader, "_ShadowMaxDistance", lights.ShadowMaxDistance);
        command.SetRayTracingIntParam(_rayTracingShader, "_HasShadowSun", lights.Sun == null ? 0 : 1);
        command.SetRayTracingIntParam(_rayTracingShader, "_ShadowLightCount", lights.ShadowLightCount);
        command.SetRayTracingIntParam(_rayTracingShader, "_VolumeLightCount", lights.VolumeLightCount);
        command.SetRayTracingIntParam(_rayTracingShader, "_DxrGiHasSun", lights.GiHasSun ? 1 : 0);
        command.SetRayTracingIntParam(_rayTracingShader, "_DxrGiLightCount", Math.Min(lights.GiLightCount, options.MaxGiLocalLights));
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrGiSunDirection", lights.GiSunDirection);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrGiSunColor", lights.GiSunColor);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeGlobal", lights.VolumeGlobal);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeHeight", lights.VolumeHeight);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeAmbient", lights.VolumeAmbient);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeAmbientSky", lights.VolumeAmbientSky);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeAmbientEquator", lights.VolumeAmbientEquator);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeAmbientGround", lights.VolumeAmbientGround);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeNoiseScale", lights.VolumeNoiseScale);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeNoiseOffset", lights.VolumeNoiseOffset);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeTemporal", lights.VolumeTemporal);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeResolve", lights.VolumeResolve);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeExtinction", lights.VolumeExtinction);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeTint", lights.VolumeTint);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeTintEdge", lights.VolumeTintEdge);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeTintParameters", lights.VolumeTintParameters);
        command.SetRayTracingVectorParam(_rayTracingShader, "_VolumeCelestial", lights.VolumeCelestial);
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_DxrVolumeNoiseAtlas",
            new RenderTargetIdentifier(_volumeNoiseAtlas));
        command.SetRayTracingTextureParam(
            _rayTracingShader, "_DxrShadowCookieAtlas", new RenderTargetIdentifier(_shadowCookieAtlas));
        command.SetRayTracingTextureParam(
            _rayTracingShader, "_DxrVolumeCookieAtlas", new RenderTargetIdentifier(_volumeCookieAtlas));
        command.SetRayTracingTextureParam(
            _rayTracingShader, "_DxrVolumeFalloffAtlas", new RenderTargetIdentifier(_volumeFalloffAtlas));
    }

    private void SetDdgiRayParameters(
        CommandBuffer command,
        DxrOptions options,
        DxrDdgiBatch batch)
    {
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrGiProbeCounts",
            new Vector4(
                _giLayout.ProbeCountX,
                _giLayout.ProbeCountY,
                _giLayout.ProbeCountZ,
                _giLayout.TotalProbes));
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrGiVolumeOrigin",
            new Vector4(_giOrigin.X, _giOrigin.Y, _giOrigin.Z, _giLayout.ProbeSpacing));
        command.SetRayTracingFloatParam(_rayTracingShader, "_DxrGiMaxRayDistance", options.GiMaxRayDistance);
        command.SetRayTracingIntParam(_rayTracingShader, "_DxrGiBatchStart", batch.StartProbe);
        command.SetRayTracingIntParam(_rayTracingShader, "_DxrGiRaysPerProbe", _giLayout.RaysPerProbe);
        command.SetRayTracingIntParam(_rayTracingShader, "_DxrGiFrameIndex", _frameIndex);
    }

    private void SetDdgiComputeParameters(
        DxrOptions options,
        DxrDdgiBatch batch,
        RenderTexture irradiance,
        RenderTexture distance)
    {
        _preLighting.SetComputeBufferParam(
            _ddgiUpdateShader, _ddgiIrradianceKernel, "_DxrGiRayBuffer", _giRayBuffer!);
        _preLighting.SetComputeBufferParam(
            _ddgiUpdateShader, _ddgiDistanceKernel, "_DxrGiRayBuffer", _giRayBuffer!);
        _preLighting.SetComputeTextureParam(
            _ddgiUpdateShader, _ddgiIrradianceKernel, "_DxrGiIrradianceOutput", irradiance);
        _preLighting.SetComputeTextureParam(
            _ddgiUpdateShader, _ddgiDistanceKernel, "_DxrGiDistanceOutput", distance);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiBatchStart", batch.StartProbe);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiBatchCount", batch.ProbeCount);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiRaysPerProbe", _giLayout.RaysPerProbe);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiFrameIndex", _frameIndex);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountX", _giLayout.ProbeCountX);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountY", _giLayout.ProbeCountY);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountZ", _giLayout.ProbeCountZ);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollX", _giScrollOffset.x);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollY", _giScrollOffset.y);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollZ", _giScrollOffset.z);
        _preLighting.SetComputeIntParam(
            _ddgiUpdateShader, "_DxrGiTexelsPerProbe", DxrDdgiLayout.TexelsPerProbe);
        _preLighting.SetComputeFloatParam(_ddgiUpdateShader, "_DxrGiHysteresis", options.GiHysteresis);
        _preLighting.SetComputeFloatParam(
            _ddgiUpdateShader, "_DxrGiMaxRayDistance", options.GiMaxRayDistance);
    }

    private void ApplyPendingGiScroll()
    {
        if (_pendingGiScrollDelta == Vector3Int.zero)
            return;

        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountX", _giLayout.ProbeCountX);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountY", _giLayout.ProbeCountY);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiProbeCountZ", _giLayout.ProbeCountZ);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollX", _giScrollOffset.x);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollY", _giScrollOffset.y);
        _preLighting.SetComputeIntParam(_ddgiUpdateShader, "_DxrGiScrollZ", _giScrollOffset.z);
        _preLighting.SetComputeIntParam(
            _ddgiUpdateShader, "_DxrGiScrollDeltaX", _pendingGiScrollDelta.x);
        _preLighting.SetComputeIntParam(
            _ddgiUpdateShader, "_DxrGiScrollDeltaY", _pendingGiScrollDelta.y);
        _preLighting.SetComputeIntParam(
            _ddgiUpdateShader, "_DxrGiScrollDeltaZ", _pendingGiScrollDelta.z);
        _preLighting.SetComputeIntParam(
            _ddgiUpdateShader, "_DxrGiTexelsPerProbe", DxrDdgiLayout.TexelsPerProbe);
        for (int history = 0; history < 2; history++)
        {
            _preLighting.SetComputeTextureParam(
                _ddgiUpdateShader,
                _ddgiClearScrolledKernel,
                "_DxrGiIrradianceOutput",
                _giIrradiance[history]!);
            _preLighting.SetComputeTextureParam(
                _ddgiUpdateShader,
                _ddgiClearScrolledKernel,
                "_DxrGiDistanceOutput",
                _giDistance[history]!);
            _preLighting.DispatchCompute(
                _ddgiUpdateShader, _ddgiClearScrolledKernel, _giLayout.TotalProbes, 1, 1);
        }
        _pendingGiScrollDelta = Vector3Int.zero;
    }

    private void ConfigureCompositeMaterial(
        DxrOptions options,
        DxrLightFrame lights,
        int currentHistory,
        Vector3 cameraPosition,
        Matrix4x4 cameraToWorld,
        Matrix4x4 cameraInverseProjection,
        float projectionFlip,
        int sourceWidth,
        int sourceHeight)
    {
        _compositeMaterial.SetInt("_EnableReflections", options.EnableReflections ? 1 : 0);
        _compositeMaterial.SetInt("_EnableShadows", ShadowOutputReady ? 1 : 0);
        _compositeMaterial.SetInt("_EnableVolumetrics", VolumeTakeoverReady ? 1 : 0);
        _compositeMaterial.SetInt(
            "_EnableGlobalIllumination",
            options.EnableDxrGlobalIllumination && GlobalIlluminationOutputReady ? 1 : 0);
        _compositeMaterial.SetInt("_DebugView", (int)options.DebugView);
        _compositeMaterial.SetFloat("_SmoothnessThreshold", options.SmoothnessThreshold);
        _compositeMaterial.SetVector("_DxrSunDirection", lights.SunDirection);
        _compositeMaterial.SetVector("_DxrSunColor", lights.SunColor);
        _compositeMaterial.SetInt("_HasShadowSun", lights.Sun == null ? 0 : 1);
        _compositeMaterial.SetInt("_ShadowLightCount", lights.ShadowLightCount);
        _compositeMaterial.SetInt("_HxFallbackReason", (int)lights.HxFallbackReason);
        _compositeMaterial.SetVector(
            "_DxrCameraOrigin",
            new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, 1f));
        _compositeMaterial.SetMatrix("_DxrCameraToWorld", cameraToWorld);
        _compositeMaterial.SetMatrix("_DxrCameraInvProjection", cameraInverseProjection);
        _compositeMaterial.SetFloat("_DxrProjectionFlip", projectionFlip);
        _compositeMaterial.SetBuffer("_DxrShadowLights", _shadowLightBuffer);
        _compositeMaterial.SetBuffer("_DxrDirectionalLights", _directionalLightBuffer);
        _compositeMaterial.SetBuffer("_DxrAtmosphere", _atmosphereBuffer);
        _compositeMaterial.SetTexture("_DxrShadowCookieAtlas", _shadowCookieAtlas);
        _compositeMaterial.SetTexture("_DxrReflectionTexture", TextureOrFallback(_reflectionHistory[currentHistory], Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrReflectionMetadata", TextureOrFallback(_reflectionMetadata, Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrShadowSun", TextureOrFallback(_shadowSun[currentHistory], Texture2D.whiteTexture));
        _compositeMaterial.SetTexture("_DxrShadowLocal", TextureOrFallback(_shadowLocal[currentHistory], Texture2D.whiteTexture));
        _compositeMaterial.SetTexture("_DxrVolumeTexture", TextureOrFallback(_volume[currentHistory], Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrVolumeDepth", TextureOrFallback(_volumeDepth[currentHistory], Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrVolumeDiagnostics", TextureOrFallback(_volumeDiagnostics, Texture2D.blackTexture));
        RenderTexture? giIrradiance = _giIrradiance[currentHistory];
        RenderTexture? giDistance = _giDistance[currentHistory];
        if (giIrradiance != null && giDistance != null)
        {
            _compositeMaterial.SetTexture("_DxrGiIrradiance", giIrradiance);
            _compositeMaterial.SetTexture("_DxrGiDistance", giDistance);
        }
        _compositeMaterial.SetVector(
            "_DxrGiProbeCounts",
            new Vector4(
                _giLayout.ProbeCountX,
                _giLayout.ProbeCountY,
                _giLayout.ProbeCountZ,
                DxrDdgiLayout.TexelsPerProbe));
        _compositeMaterial.SetVector(
            "_DxrGiVolumeOrigin",
            new Vector4(_giOrigin.X, _giOrigin.Y, _giOrigin.Z, _giLayout.ProbeSpacing));
        _compositeMaterial.SetVector(
            "_DxrGiScrollOffset",
            new Vector4(_giScrollOffset.x, _giScrollOffset.y, _giScrollOffset.z, 0f));
        _compositeMaterial.SetVector(
            "_DxrGiSettings",
            new Vector4(
                options.GiIntensity,
                options.GiNormalBias,
                options.GiViewBias,
                options.GiMaxRayDistance));
        _compositeMaterial.SetVector(
            "_DxrTextureSize",
            _reflection == null
                ? new Vector4(1f, 1f, 1f, 1f)
                : new Vector4(_reflection.width, _reflection.height, 1f / _reflection.width, 1f / _reflection.height));
        _compositeMaterial.SetVector("_DxrSourceSize", new Vector4(sourceWidth, sourceHeight, 1f / sourceWidth, 1f / sourceHeight));
        RenderTexture? volume = _volume[currentHistory];
        _compositeMaterial.SetVector(
            "_DxrVolumeSize",
            volume == null
                ? new Vector4(1f, 1f, 1f, 1f)
                : new Vector4(volume.width, volume.height, 1f / volume.width, 1f / volume.height));
    }

    private void EnsureTargets(int sourceWidth, int sourceHeight, DxrOptions options)
    {
        if (options.EnableReflections)
        {
            EnsurePair(ref _reflection, ref _reflectionMetadata,
                Scaled(sourceWidth, options.RenderScale), Scaled(sourceHeight, options.RenderScale),
                "Reflections", RenderTextureFormat.ARGBHalf, RenderTextureFormat.ARGBFloat, options.DiagnosticLogging);
            int width = _reflection!.width, height = _reflection.height;
            EnsureSingle(ref _reflectionNormal, width, height, "Reflection normals", RenderTextureFormat.ARGBHalf);
            EnsureHistoryPair(_reflectionHistory, width, height, "Reflection radiance", RenderTextureFormat.ARGBHalf, options.DiagnosticLogging);
            EnsureHistoryPair(_reflectionHistoryMeta, width, height, "Reflection history metadata", RenderTextureFormat.ARGBFloat, options.DiagnosticLogging);
            EnsureHistoryPair(_reflectionHistoryNormal, width, height, "Reflection history normals", RenderTextureFormat.ARGBHalf, options.DiagnosticLogging);
        }
        else
        {
            ReleaseTarget(ref _reflection);
            ReleaseTarget(ref _reflectionMetadata);
            ReleaseTarget(ref _reflectionNormal);
            for (int i = 0; i < 2; i++)
            {
                ReleaseTarget(ref _reflectionHistory[i]);
                ReleaseTarget(ref _reflectionHistoryMeta[i]);
                ReleaseTarget(ref _reflectionHistoryNormal[i]);
            }
            _reflectionHistoryValid = false;
        }

        if (options.EnableDxrSunShadows || options.EnableDxrLocalShadows)
        {
            int shadowWidth = Scaled(sourceWidth, options.ShadowRenderScale);
            int shadowHeight = Scaled(sourceHeight, options.ShadowRenderScale);
            EnsureHistoryPair(_shadowSun, shadowWidth, shadowHeight, "Shadow Sun", RenderTextureFormat.RGHalf, options.DiagnosticLogging);
            EnsureHistoryPair(_shadowLocal, shadowWidth * 4, shadowHeight, "Shadow Local", RenderTextureFormat.ARGBHalf, options.DiagnosticLogging);
        }
        else
        {
            ReleaseTarget(ref _shadowSun[0]);
            ReleaseTarget(ref _shadowSun[1]);
            ReleaseTarget(ref _shadowLocal[0]);
            ReleaseTarget(ref _shadowLocal[1]);
            _shadowHistoryValid = false;
        }

        if (options.EnableDxrVolumetricLighting)
        {
            int volumeWidth = Scaled(sourceWidth, options.VolumetricRenderScale);
            int volumeHeight = Scaled(sourceHeight, options.VolumetricRenderScale);
            EnsureHistoryPair(_volume, volumeWidth, volumeHeight, "Volumetrics", RenderTextureFormat.ARGBHalf, options.DiagnosticLogging);
            EnsureHistoryPair(_volumeDepth, volumeWidth, volumeHeight, "Volumetric Depth", RenderTextureFormat.RFloat, options.DiagnosticLogging);
            EnsureHistoryPair(_volumeSurface, volumeWidth, volumeHeight, "Volumetric Surface", RenderTextureFormat.ARGBFloat, options.DiagnosticLogging);
            EnsureHistoryPair(_volumeNormal, volumeWidth, volumeHeight, "Volumetric Normal", RenderTextureFormat.ARGBHalf, options.DiagnosticLogging);
            EnsureSingle(ref _volumeRaw, volumeWidth, volumeHeight, "Volumetric Raw", RenderTextureFormat.ARGBHalf);
            EnsureSingle(ref _volumeRawDepth, volumeWidth, volumeHeight, "Volumetric Raw Depth", RenderTextureFormat.RFloat);
            EnsureSingle(ref _volumeDiagnostics, volumeWidth, volumeHeight, "Volumetric Diagnostics", RenderTextureFormat.ARGBHalf);
        }
        else
        {
            ReleaseTarget(ref _volume[0]);
            ReleaseTarget(ref _volume[1]);
            ReleaseTarget(ref _volumeDepth[0]);
            ReleaseTarget(ref _volumeDepth[1]);
            ReleaseTarget(ref _volumeSurface[0]);
            ReleaseTarget(ref _volumeSurface[1]);
            ReleaseTarget(ref _volumeNormal[0]);
            ReleaseTarget(ref _volumeNormal[1]);
            ReleaseTarget(ref _volumeRaw);
            ReleaseTarget(ref _volumeRawDepth);
            ReleaseTarget(ref _volumeDiagnostics);
            _volumeHistoryValid = false;
        }
    }

    private void EnsureGlobalIlluminationTargets(DxrOptions options, Vector3 cameraPosition)
    {
        if (!options.EnableDxrGlobalIllumination)
        {
            ReleaseGlobalIlluminationTargets();
            return;
        }

        DxrDdgiLayout layout = DxrDdgiPolicy.Layout(options);
        DxrPoint origin = DxrDdgiPolicy.SnapOrigin(
            new DxrPoint(cameraPosition.x, cameraPosition.y, cameraPosition.z),
            layout);
        bool layoutChanged = layout != _giLayout || _giRayBuffer == null ||
            _giIrradiance[0] == null || _giIrradiance[1] == null ||
            _giDistance[0] == null || _giDistance[1] == null;
        if (layoutChanged)
        {
            ReleaseGlobalIlluminationTargets();
            _giLayout = layout;
            _giOrigin = origin;
            _hasGiOrigin = true;
            _giRayBuffer = new ComputeBuffer(
                layout.ProbesPerFrame * layout.RaysPerProbe,
                4 * sizeof(float),
                ComputeBufferType.Structured);
            _giIrradiance[0] = CreateArrayTarget(
                "[ZeepCentraal RTXGI] Irradiance A",
                layout.AtlasWidth,
                layout.AtlasHeight,
                layout.ProbeCountY,
                RenderTextureFormat.ARGBHalf);
            _giIrradiance[1] = CreateArrayTarget(
                "[ZeepCentraal RTXGI] Irradiance B",
                layout.AtlasWidth,
                layout.AtlasHeight,
                layout.ProbeCountY,
                RenderTextureFormat.ARGBHalf);
            _giDistance[0] = CreateArrayTarget(
                "[ZeepCentraal RTXGI] Distance A",
                layout.AtlasWidth,
                layout.AtlasHeight,
                layout.ProbeCountY,
                RenderTextureFormat.ARGBFloat);
            _giDistance[1] = CreateArrayTarget(
                "[ZeepCentraal RTXGI] Distance B",
                layout.AtlasWidth,
                layout.AtlasHeight,
                layout.ProbeCountY,
                RenderTextureFormat.ARGBFloat);
            ResetGlobalIllumination();
            if (options.DiagnosticLogging)
            {
                _logger.LogInfo(
                    $"RTXGI DDGI volume created: {layout.ProbeCountX}x{layout.ProbeCountY}x" +
                    $"{layout.ProbeCountZ}, spacing {layout.ProbeSpacing:F1} m, " +
                    $"{layout.RaysPerProbe} rays/probe, {layout.ProbesPerFrame} probes/frame.");
            }
            return;
        }

        if (!_hasGiOrigin || !DxrDdgiPolicy.SameOrigin(origin, _giOrigin))
        {
            Vector3Int delta = new Vector3Int(
                Mathf.RoundToInt((origin.X - _giOrigin.X) / layout.ProbeSpacing),
                Mathf.RoundToInt((origin.Y - _giOrigin.Y) / layout.ProbeSpacing),
                Mathf.RoundToInt((origin.Z - _giOrigin.Z) / layout.ProbeSpacing));
            _giOrigin = origin;
            _hasGiOrigin = true;
            _pendingGiScrollDelta += delta;
            if (Math.Abs(_pendingGiScrollDelta.x) >= layout.ProbeCountX ||
                Math.Abs(_pendingGiScrollDelta.y) >= layout.ProbeCountY ||
                Math.Abs(_pendingGiScrollDelta.z) >= layout.ProbeCountZ)
            {
                ResetGlobalIllumination();
                return;
            }
            _giScrollOffset = new Vector3Int(
                PositiveModulo(_giScrollOffset.x + delta.x, layout.ProbeCountX),
                PositiveModulo(_giScrollOffset.y + delta.y, layout.ProbeCountY),
                PositiveModulo(_giScrollOffset.z + delta.z, layout.ProbeCountZ));
        }
    }

    private void ResetGlobalIllumination()
    {
        _giScheduler.Reset();
        GlobalIlluminationOutputReady = false;
        _giScrollOffset = Vector3Int.zero;
        _pendingGiScrollDelta = Vector3Int.zero;
        ClearArrayTarget(_giIrradiance[0]);
        ClearArrayTarget(_giIrradiance[1]);
        ClearArrayTarget(_giDistance[0]);
        ClearArrayTarget(_giDistance[1]);
    }

    private void ReleaseGlobalIlluminationTargets()
    {
        _giRayBuffer?.Release();
        _giRayBuffer = null;
        ReleaseTarget(ref _giIrradiance[0]);
        ReleaseTarget(ref _giIrradiance[1]);
        ReleaseTarget(ref _giDistance[0]);
        ReleaseTarget(ref _giDistance[1]);
        _giLayout = default;
        _hasGiOrigin = false;
        _giScheduler.Reset();
        GlobalIlluminationOutputReady = false;
        _giScrollOffset = Vector3Int.zero;
        _pendingGiScrollDelta = Vector3Int.zero;
    }

    private void EnsurePair(ref RenderTexture? first, ref RenderTexture? second, int width, int height,
        string label, RenderTextureFormat firstFormat, RenderTextureFormat secondFormat, bool diagnostics)
    {
        if (first != null && second != null && first.width == width && first.height == height)
            return;
        ReleaseTarget(ref first);
        ReleaseTarget(ref second);
        first = CreateTarget($"[ZeepCentraal DXR] {label}", width, height, firstFormat);
        second = CreateTarget($"[ZeepCentraal DXR] {label} Metadata", width, height, secondFormat);
        ResetTemporalHistory();
        if (diagnostics)
            _logger.LogInfo($"DXR {label} targets created: {width}x{height}.");
    }

    private void EnsureHistoryPair(RenderTexture?[] targets, int width, int height, string label,
        RenderTextureFormat format, bool diagnostics)
    {
        if (targets[0] != null && targets[1] != null && targets[0]!.width == width && targets[0]!.height == height)
            return;
        ReleaseTarget(ref targets[0]);
        ReleaseTarget(ref targets[1]);
        targets[0] = CreateTarget($"[ZeepCentraal DXR] {label} A", width, height, format);
        targets[1] = CreateTarget($"[ZeepCentraal DXR] {label} B", width, height, format);
        ResetTemporalHistory();
        if (diagnostics)
            _logger.LogInfo($"DXR {label} history created: {width}x{height}.");
    }

    private void EnsureSingle(
        ref RenderTexture? target,
        int width,
        int height,
        string label,
        RenderTextureFormat format)
    {
        if (target != null && target.width == width && target.height == height)
            return;
        ReleaseTarget(ref target);
        target = CreateTarget($"[ZeepCentraal DXR] {label}", width, height, format);
        ResetTemporalHistory();
    }

    private void DetachCamera()
    {
        Suspend();
        if (_camera != null)
        {
            _camera.RemoveCommandBuffer(CameraEvent.BeforeLighting, _preLighting);
            _camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _composite);
            if (_addedDepthMode)
                _camera.depthTextureMode &= ~DepthTextureMode.Depth;
        }
        _camera = null;
        _addedDepthMode = false;
    }

    private void ReleaseTargets()
    {
        ReleaseTarget(ref _reflection);
        ReleaseTarget(ref _reflectionMetadata);
        ReleaseTarget(ref _reflectionNormal);
        for (int i = 0; i < 2; i++)
        {
            ReleaseTarget(ref _reflectionHistory[i]);
            ReleaseTarget(ref _reflectionHistoryMeta[i]);
            ReleaseTarget(ref _reflectionHistoryNormal[i]);
        }
        _reflectionHistoryValid = false;
        ReleaseTarget(ref _shadowSun[0]);
        ReleaseTarget(ref _shadowSun[1]);
        ReleaseTarget(ref _shadowLocal[0]);
        ReleaseTarget(ref _shadowLocal[1]);
        ReleaseTarget(ref _volume[0]);
        ReleaseTarget(ref _volume[1]);
        ReleaseTarget(ref _volumeDepth[0]);
        ReleaseTarget(ref _volumeDepth[1]);
        ReleaseTarget(ref _volumeSurface[0]);
        ReleaseTarget(ref _volumeSurface[1]);
        ReleaseTarget(ref _volumeNormal[0]);
        ReleaseTarget(ref _volumeNormal[1]);
        ReleaseTarget(ref _volumeRaw);
        ReleaseTarget(ref _volumeRawDepth);
        ReleaseTarget(ref _volumeDiagnostics);
        ReleaseGlobalIlluminationTargets();
        ResetHistory();
    }

    private void UploadLightBuffers(DxrLightFrame lights)
    {
        _shadowLightBuffer.SetData(lights.ShadowData);
        _volumeLightBuffer.SetData(lights.VolumeData);
        _atmosphereBuffer.SetData(lights.AtmosphereData);
        _directionalLightBuffer.SetData(lights.DirectionalData);
        _giLightBuffer.SetData(lights.GiData);
        UpdateAtlas(lights.ShadowCookies, lights.ShadowLightCount, _shadowCookieIds, _shadowCookieAtlas);
        UpdateAtlas(lights.VolumeCookies, lights.VolumeLightCount, _volumeCookieIds, _volumeCookieAtlas);
        UpdateAtlas(lights.VolumeFalloffs, lights.VolumeLightCount, _volumeFalloffIds, _volumeFalloffAtlas);
        UpdateNoiseAtlas(lights);
    }

    private void UpdateNoiseAtlas(DxrLightFrame lights)
    {
        _noiseCopy.Clear();
        bool changed = AddNoiseCopy(lights.VolumeNoiseTexture ?? _fallbackNoise, 0);
        changed |= AddNoiseCopy(lights.VolumeDirectionalNoiseTexture ?? _fallbackNoise, 1);
        for (int index = 0; index < lights.VolumeLightCount; index++)
            changed |= AddNoiseCopy(lights.VolumeNoiseTextures[index] ?? _fallbackNoise, index + 2);
        if (changed)
            Graphics.ExecuteCommandBuffer(_noiseCopy);
    }

    private bool AddNoiseCopy(Texture3D source, int slice)
    {
        int id = source.GetInstanceID();
        if (_volumeNoiseIds[slice] == id)
            return false;
        _noiseCopy.SetComputeTextureParam(
            _volumetricResolveShader,
            _noiseCopyKernel,
            "_DxrNoiseSource",
            new RenderTargetIdentifier(source));
        _noiseCopy.SetComputeTextureParam(
            _volumetricResolveShader,
            _noiseCopyKernel,
            "_DxrNoiseAtlas",
            new RenderTargetIdentifier(_volumeNoiseAtlas));
        _noiseCopy.SetComputeIntParam(_volumetricResolveShader, "_DxrNoiseSlice", slice);
        _noiseCopy.DispatchCompute(_volumetricResolveShader, _noiseCopyKernel, 8, 8, 8);
        _volumeNoiseIds[slice] = id;
        return true;
    }

    private void UpdateAtlas(Texture?[] sources, int count, int[] cachedIds, Texture2DArray atlas)
    {
        for (int index = 0; index < count; index++)
        {
            Texture source = sources[index] is Texture2D texture ? texture : Texture2D.whiteTexture;
            int id = source.GetInstanceID();
            if (cachedIds[index] == id)
                continue;
            Graphics.Blit(source, _atlasStaging);
            Graphics.CopyTexture(_atlasStaging, 0, 0, atlas, index, 0);
            cachedIds[index] = id;
        }
    }

    private static int Scaled(int source, float scale) => Math.Max(1, Mathf.CeilToInt(source * scale));

    private static int PositiveModulo(int value, int divisor)
    {
        int result = value % divisor;
        return result < 0 ? result + divisor : result;
    }

    private static Texture TextureOrFallback(RenderTexture? texture, Texture fallback)
        => texture == null ? fallback : texture;

    private static RenderTexture CreateTarget(string name, int width, int height, RenderTextureFormat format)
    {
        var texture = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
        {
            name = name,
            enableRandomWrite = true,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            useMipMap = false,
            autoGenerateMips = false,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.Create();
        return texture;
    }

    private static RenderTexture CreateArrayTarget(
        string name,
        int width,
        int height,
        int layers,
        RenderTextureFormat format)
    {
        var texture = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
        {
            name = name,
            dimension = TextureDimension.Tex2DArray,
            volumeDepth = layers,
            enableRandomWrite = true,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            useMipMap = false,
            autoGenerateMips = false,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.Create();
        return texture;
    }

    private static void ClearArrayTarget(RenderTexture? texture)
    {
        if (texture == null)
            return;
        RenderTexture? previous = RenderTexture.active;
        for (int layer = 0; layer < texture.volumeDepth; layer++)
        {
            Graphics.SetRenderTarget(texture, 0, CubemapFace.Unknown, layer);
            GL.Clear(false, true, Color.clear);
        }
        RenderTexture.active = previous;
    }

    private static void ReleaseTarget(ref RenderTexture? texture)
    {
        if (texture == null)
            return;
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    private static Cubemap CreateFallbackSky()
    {
        var cubemap = new Cubemap(1, TextureFormat.RGBA32, false)
        {
            name = "[ZeepCentraal DXR] Fallback Sky",
            hideFlags = HideFlags.HideAndDontSave,
        };
        for (int face = 0; face < 6; face++)
            cubemap.SetPixel((CubemapFace)face, 0, 0, Color.black);
        cubemap.Apply(false, true);
        return cubemap;
    }

    private static Texture3D CreateFallbackNoise()
    {
        var texture = new Texture3D(1, 1, 1, TextureFormat.RGBA32, false)
        {
            name = "[ZeepCentraal DXR] Fallback Noise",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        texture.SetPixel(0, 0, 0, Color.white);
        texture.Apply(false, true);
        return texture;
    }

    private static Texture2DArray CreateAtlas(string label, int slices)
    {
        var texture = new Texture2DArray(128, 128, slices, TextureFormat.RGBA32, false, true)
        {
            name = $"[ZeepCentraal DXR] {label}",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        texture.Apply(false, false);
        return texture;
    }

    private static RenderTexture CreateAtlasStaging()
    {
        var texture = new RenderTexture(128, 128, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            name = "[ZeepCentraal DXR] Texture Atlas Staging",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            useMipMap = false,
            autoGenerateMips = false,
        };
        texture.Create();
        return texture;
    }

    private static RenderTexture CreateNoiseAtlas()
    {
        var texture = new RenderTexture(32, 32, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            name = "[ZeepCentraal DXR] Volume Noise Atlas",
            dimension = TextureDimension.Tex3D,
            volumeDepth = 32 * (DxrLightFrame.MaximumVolumetricLights + 2),
            enableRandomWrite = true,
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            useMipMap = false,
            autoGenerateMips = false,
        };
        texture.Create();
        return texture;
    }

    private static int[] CreateIdArray(int length)
    {
        var ids = new int[length];
        for (int index = 0; index < ids.Length; index++)
            ids[index] = int.MinValue;
        return ids;
    }
}
