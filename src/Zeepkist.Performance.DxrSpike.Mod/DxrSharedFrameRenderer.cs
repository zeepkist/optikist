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

    private static readonly int OriginalFrameId = Shader.PropertyToID("_ZeepCentraalDxrOriginalFrame");

    private readonly ManualLogSource _logger;
    private readonly RayTracingShader _rayTracingShader;
    private readonly Material _compositeMaterial;
    private readonly CommandBuffer _preLighting = new CommandBuffer { name = "ZeepCentraal DXR Pre-Lighting" };
    private readonly CommandBuffer _composite = new CommandBuffer { name = "ZeepCentraal DXR Composite" };
    private readonly Cubemap _fallbackSky;

    private Camera? _camera;
    private DxrCameraHook? _hook;
    private RenderTexture? _reflection;
    private RenderTexture? _reflectionMetadata;
    private readonly RenderTexture?[] _shadowSun = new RenderTexture?[2];
    private readonly RenderTexture?[] _shadowLocal = new RenderTexture?[2];
    private readonly RenderTexture?[] _volume = new RenderTexture?[2];
    private readonly RenderTexture?[] _volumeDepth = new RenderTexture?[2];
    private bool _addedDepthMode;
    private bool _shadowHistoryValid;
    private bool _volumeHistoryValid;
    private int _frameIndex;
    private bool _hasPreviousCamera;
    private Matrix4x4 _previousViewProjection;
    private Vector3 _previousCameraPosition;
    private Quaternion _previousCameraRotation;

    public DxrSharedFrameRenderer(DxrAssets assets, ManualLogSource logger)
    {
        _logger = logger;
        _rayTracingShader = assets.RayTracingShader;
        _compositeMaterial = new Material(assets.CompositeShader)
        {
            name = "[ZeepCentraal DXR] Composite",
            hideFlags = HideFlags.HideAndDontSave,
        };
        _fallbackSky = CreateFallbackSky();
    }

    public bool ShadowOutputReady { get; private set; }
    public bool VolumeOutputReady { get; private set; }
    public bool VolumeTakeoverReady { get; private set; }

    public void Attach(Camera camera)
    {
        if (_camera == camera)
            return;
        DetachCamera();
        _camera = camera;
        _addedDepthMode = (camera.depthTextureMode & DepthTextureMode.Depth) == 0;
        camera.depthTextureMode |= DepthTextureMode.Depth;
        camera.AddCommandBuffer(CameraEvent.AfterGBuffer, _preLighting);
        camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _composite);
        _hook = camera.gameObject.AddComponent<DxrCameraHook>();
        _hook.hideFlags = HideFlags.HideAndDontSave;
        _hook.Initialize(camera);
    }

    public void Prepare(
        Camera camera,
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
        EnsureTargets(sourceWidth, sourceHeight, options);
        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false);
        Matrix4x4 inverseProjection = gpuProjection.inverse;
        Matrix4x4 cameraToWorld = camera.cameraToWorldMatrix;
        Matrix4x4 currentViewProjection = gpuProjection * camera.worldToCameraMatrix;
        if (_hasPreviousCamera && DxrHistoryPolicy.ShouldReset(
                false, false, false, false, false,
                (camera.transform.position - _previousCameraPosition).sqrMagnitude,
                4f,
                Quaternion.Angle(camera.transform.rotation, _previousCameraRotation),
                25f))
        {
            ResetHistory();
        }
        int currentHistory = _frameIndex & 1;
        int previousHistory = 1 - currentHistory;

        ShadowOutputReady = (options.EnableDxrSunShadows && lights.Sun != null) ||
            (options.EnableDxrLocalShadows && lights.ShadowLightCount != 0);
        VolumeOutputReady = options.EnableDxrVolumetricLighting && lights.VolumeEnabled;
        VolumeTakeoverReady = VolumeOutputReady && _volumeHistoryValid;

        BuildPreLighting(
            camera, options, geometry, lights, accelerationStructure, inverseProjection, cameraToWorld,
            sourceWidth, sourceHeight, currentHistory, previousHistory);
        BuildComposite(
            camera, options, lights, accelerationStructure, inverseProjection, cameraToWorld,
            skyCubemap, sourceWidth, sourceHeight, currentHistory, previousHistory);

        _shadowHistoryValid |= ShadowOutputReady;
        _volumeHistoryValid |= VolumeOutputReady;
        _previousViewProjection = currentViewProjection;
        _previousCameraPosition = camera.transform.position;
        _previousCameraRotation = camera.transform.rotation;
        _hasPreviousCamera = true;
        _frameIndex++;
    }

    public void ResetHistory()
    {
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
    }

    public void Dispose()
    {
        DetachCamera();
        ReleaseTargets();
        _preLighting.Release();
        _composite.Release();
        UnityEngine.Object.Destroy(_compositeMaterial);
        UnityEngine.Object.Destroy(_fallbackSky);
    }

    private void BuildPreLighting(
        Camera camera,
        DxrOptions options,
        DxrSceneGeometry geometry,
        DxrLightFrame lights,
        RayTracingAccelerationStructure accelerationStructure,
        Matrix4x4 inverseProjection,
        Matrix4x4 cameraToWorld,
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
        if (!shadows || _shadowSun[currentHistory] == null || _shadowLocal[currentHistory] == null)
            return;

        RenderTexture outputSun = _shadowSun[currentHistory]!;
        RenderTexture outputLocal = _shadowLocal[currentHistory]!;
        _preLighting.BeginSample("ZeepCentraal DXR Shadow Dispatch");
        SetCommonRayParameters(
            _preLighting, accelerationStructure, inverseProjection, cameraToWorld,
            camera.transform.position, sourceWidth, sourceHeight);
        SetLightRayParameters(_preLighting, lights);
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
        _preLighting.SetRayTracingIntParam(_rayTracingShader, "_ShadowHistoryValid", _shadowHistoryValid ? 1 : 0);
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

    private void BuildComposite(
        Camera camera,
        DxrOptions options,
        DxrLightFrame lights,
        RayTracingAccelerationStructure accelerationStructure,
        Matrix4x4 inverseProjection,
        Matrix4x4 cameraToWorld,
        Cubemap? skyCubemap,
        int sourceWidth,
        int sourceHeight,
        int currentHistory,
        int previousHistory)
    {
        _composite.Clear();
        SetCommonRayParameters(
            _composite, accelerationStructure, inverseProjection, cameraToWorld,
            camera.transform.position, sourceWidth, sourceHeight);
        SetLightRayParameters(_composite, lights);

        if (options.EnableReflections && _reflection != null && _reflectionMetadata != null)
        {
            _composite.BeginSample("ZeepCentraal DXR Reflection Dispatch");
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_Output", _reflection);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_OutputMetadata", _reflectionMetadata);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_SkyCubemap", skyCubemap ?? _fallbackSky);
            _composite.SetRayTracingFloatParam(_rayTracingShader, "_MaxRayDistance", options.MaxRayDistance);
            _composite.SetRayTracingFloatParam(_rayTracingShader, "_SmoothnessThreshold", options.SmoothnessThreshold);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex);
            _composite.DispatchRays(
                _rayTracingShader,
                ReflectionRayGeneration,
                (uint)_reflection.width,
                (uint)_reflection.height,
                1,
                camera);
            _composite.EndSample("ZeepCentraal DXR Reflection Dispatch");
        }

        RenderTexture? currentVolume = _volume[currentHistory];
        RenderTexture? currentVolumeDepth = _volumeDepth[currentHistory];
        if (options.EnableDxrVolumetricLighting && lights.VolumeEnabled &&
            currentVolume != null && currentVolumeDepth != null)
        {
            _composite.BeginSample("ZeepCentraal DXR Volumetric Dispatch");
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_VolumeOutput", currentVolume);
            _composite.SetRayTracingTextureParam(_rayTracingShader, "_VolumeDepthOutput", currentVolumeDepth);
            _composite.SetRayTracingTextureParam(
                _rayTracingShader,
                "_PreviousVolume",
                _volume[previousHistory] ?? currentVolume);
            _composite.SetRayTracingTextureParam(
                _rayTracingShader,
                "_PreviousVolumeDepth",
                _volumeDepth[previousHistory] ?? currentVolumeDepth);
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_VolumeGlobal", lights.VolumeGlobal);
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_VolumeHeight", lights.VolumeHeight);
            _composite.SetRayTracingVectorParam(_rayTracingShader, "_VolumeAmbient", lights.VolumeAmbient);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_VolumeHistoryValid", _volumeHistoryValid ? 1 : 0);
            _composite.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex);
            _composite.DispatchRays(
                _rayTracingShader,
                VolumetricRayGeneration,
                (uint)currentVolume.width,
                (uint)currentVolume.height,
                1,
                camera);
            _composite.EndSample("ZeepCentraal DXR Volumetric Dispatch");
        }

        ConfigureCompositeMaterial(options, lights, inverseProjection, cameraToWorld, camera.transform.position,
            currentHistory, sourceWidth, sourceHeight);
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
        Matrix4x4 inverseProjection,
        Matrix4x4 cameraToWorld,
        Vector3 cameraPosition,
        int sourceWidth,
        int sourceHeight)
    {
        command.SetRayTracingShaderPass(_rayTracingShader, CapturePass);
        command.SetRayTracingAccelerationStructure(_rayTracingShader, "_AccelerationStructure", accelerationStructure);
        command.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraDepthTexture",
            new RenderTargetIdentifier(BuiltinRenderTextureType.Depth));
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
        command.SetRayTracingMatrixParam(_rayTracingShader, "_CameraInverseProjection", inverseProjection);
        command.SetRayTracingMatrixParam(_rayTracingShader, "_CameraToWorld", cameraToWorld);
        command.SetRayTracingMatrixParam(
            _rayTracingShader,
            "_PreviousViewProjection",
            _hasPreviousCamera ? _previousViewProjection : Matrix4x4.identity);
        command.SetRayTracingVectorParam(
            _rayTracingShader,
            "_SourceSize",
            new Vector4(sourceWidth, sourceHeight, 1f / sourceWidth, 1f / sourceHeight));
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrCameraPosition", cameraPosition);
    }

    private void SetLightRayParameters(CommandBuffer command, DxrLightFrame lights)
    {
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrSunDirection", lights.SunDirection);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrSunColor", lights.SunColor);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrVolumeSunDirection", lights.VolumeSunDirection);
        command.SetRayTracingVectorParam(_rayTracingShader, "_DxrVolumeSunColor", lights.VolumeSunColor);
        command.SetRayTracingFloatParam(_rayTracingShader, "_ShadowMaxDistance", lights.ShadowMaxDistance);
        command.SetRayTracingIntParam(_rayTracingShader, "_HasShadowSun", lights.Sun == null ? 0 : 1);
        command.SetRayTracingIntParam(_rayTracingShader, "_ShadowLightCount", lights.ShadowLightCount);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_ShadowLightPositions", lights.ShadowPositions);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_ShadowLightDirections", lights.ShadowDirections);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_ShadowLightColors", lights.ShadowColors);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_ShadowLightParameters", lights.ShadowParameters);
        command.SetRayTracingIntParam(_rayTracingShader, "_VolumeLightCount", lights.VolumeLightCount);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_VolumeLightPositions", lights.VolumePositions);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_VolumeLightDirections", lights.VolumeDirections);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_VolumeLightColors", lights.VolumeColors);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_VolumeLightScattering", lights.VolumeScattering);
        command.SetRayTracingVectorArrayParam(_rayTracingShader, "_VolumeLightFlags", lights.VolumeFlags);
    }

    private void ConfigureCompositeMaterial(
        DxrOptions options,
        DxrLightFrame lights,
        Matrix4x4 inverseProjection,
        Matrix4x4 cameraToWorld,
        Vector3 cameraPosition,
        int currentHistory,
        int sourceWidth,
        int sourceHeight)
    {
        _compositeMaterial.SetInt("_EnableReflections", options.EnableReflections ? 1 : 0);
        _compositeMaterial.SetInt("_EnableShadows", ShadowOutputReady ? 1 : 0);
        _compositeMaterial.SetInt("_EnableVolumetrics", VolumeOutputReady ? 1 : 0);
        _compositeMaterial.SetInt("_DebugView", (int)options.DebugView);
        _compositeMaterial.SetFloat("_SmoothnessThreshold", options.SmoothnessThreshold);
        _compositeMaterial.SetMatrix("_CameraInverseProjection", inverseProjection);
        _compositeMaterial.SetMatrix("_DxrCameraToWorld", cameraToWorld);
        _compositeMaterial.SetVector("_DxrCameraPosition", cameraPosition);
        _compositeMaterial.SetVector("_DxrSunDirection", lights.SunDirection);
        _compositeMaterial.SetVector("_DxrSunColor", lights.SunColor);
        _compositeMaterial.SetInt("_HasShadowSun", lights.Sun == null ? 0 : 1);
        _compositeMaterial.SetInt("_ShadowLightCount", lights.ShadowLightCount);
        _compositeMaterial.SetVectorArray("_ShadowLightPositions", lights.ShadowPositions);
        _compositeMaterial.SetVectorArray("_ShadowLightDirections", lights.ShadowDirections);
        _compositeMaterial.SetVectorArray("_ShadowLightColors", lights.ShadowColors);
        _compositeMaterial.SetVectorArray("_ShadowLightParameters", lights.ShadowParameters);
        _compositeMaterial.SetTexture("_DxrReflectionTexture", TextureOrFallback(_reflection, Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrReflectionMetadata", TextureOrFallback(_reflectionMetadata, Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrShadowSun", TextureOrFallback(_shadowSun[currentHistory], Texture2D.whiteTexture));
        _compositeMaterial.SetTexture("_DxrShadowLocal", TextureOrFallback(_shadowLocal[currentHistory], Texture2D.whiteTexture));
        _compositeMaterial.SetTexture("_DxrVolumeTexture", TextureOrFallback(_volume[currentHistory], Texture2D.blackTexture));
        _compositeMaterial.SetTexture("_DxrVolumeDepth", TextureOrFallback(_volumeDepth[currentHistory], Texture2D.blackTexture));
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
                "Reflections", RenderTextureFormat.ARGBHalf, RenderTextureFormat.RGHalf, options.DiagnosticLogging);
        }
        else
        {
            ReleaseTarget(ref _reflection);
            ReleaseTarget(ref _reflectionMetadata);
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
            EnsureHistoryPair(_volumeDepth, volumeWidth, volumeHeight, "Volumetric Depth", RenderTextureFormat.RHalf, options.DiagnosticLogging);
        }
        else
        {
            ReleaseTarget(ref _volume[0]);
            ReleaseTarget(ref _volume[1]);
            ReleaseTarget(ref _volumeDepth[0]);
            ReleaseTarget(ref _volumeDepth[1]);
            _volumeHistoryValid = false;
        }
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
        ResetHistory();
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
        ResetHistory();
        if (diagnostics)
            _logger.LogInfo($"DXR {label} history created: {width}x{height}.");
    }

    private void DetachCamera()
    {
        Suspend();
        if (_camera != null)
        {
            _camera.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _preLighting);
            _camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _composite);
            if (_addedDepthMode)
                _camera.depthTextureMode &= ~DepthTextureMode.Depth;
        }
        if (_hook != null)
            UnityEngine.Object.Destroy(_hook);
        _hook = null;
        _camera = null;
        _addedDepthMode = false;
    }

    private void ReleaseTargets()
    {
        ReleaseTarget(ref _reflection);
        ReleaseTarget(ref _reflectionMetadata);
        ReleaseTarget(ref _shadowSun[0]);
        ReleaseTarget(ref _shadowSun[1]);
        ReleaseTarget(ref _shadowLocal[0]);
        ReleaseTarget(ref _shadowLocal[1]);
        ReleaseTarget(ref _volume[0]);
        ReleaseTarget(ref _volume[1]);
        ReleaseTarget(ref _volumeDepth[0]);
        ReleaseTarget(ref _volumeDepth[1]);
        ResetHistory();
    }

    private static int Scaled(int source, float scale) => Math.Max(1, Mathf.CeilToInt(source * scale));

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
}
