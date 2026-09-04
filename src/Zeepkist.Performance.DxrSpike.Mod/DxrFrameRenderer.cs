using System;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrFrameRenderer : IDisposable
{
    private const string CapturePass = "ZeepCentraalDxrCapture";
    private const string RayGenerationName = "DxrReflectionsRaygen";
    private const string CommandBufferName = "ZeepCentraal DXR Reflections";
    private const string DispatchSampleName = "ZeepCentraal DXR Ray Dispatch";
    private const string CompositeSampleName = "ZeepCentraal DXR Composite";

    private static readonly int OriginalFrameId = Shader.PropertyToID("_ZeepCentraalDxrOriginalFrame");

    private readonly ManualLogSource _logger;
    private readonly RayTracingShader _rayTracingShader;
    private readonly Material _compositeMaterial;
    private readonly CommandBuffer _commandBuffer;
    private readonly Cubemap _fallbackSky;

    private Camera? _camera;
    private DxrCameraHook? _hook;
    private RenderTexture? _reflectionTexture;
    private RenderTexture? _metadataTexture;
    private bool _addedDepthMode;
    private int _frameIndex;

    public DxrFrameRenderer(DxrAssets assets, ManualLogSource logger)
    {
        _logger = logger;
        _rayTracingShader = assets.RayTracingShader;
        _compositeMaterial = new Material(assets.CompositeShader)
        {
            name = "[ZeepCentraal DXR] Composite",
            hideFlags = HideFlags.HideAndDontSave,
        };
        _commandBuffer = new CommandBuffer { name = CommandBufferName };
        _fallbackSky = CreateFallbackSky();
    }

    public void Attach(Camera camera)
    {
        if (_camera == camera)
            return;

        DetachCamera();
        _camera = camera;
        _addedDepthMode = (camera.depthTextureMode & DepthTextureMode.Depth) == 0;
        camera.depthTextureMode |= DepthTextureMode.Depth;
        camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _commandBuffer);
        _hook = camera.gameObject.AddComponent<DxrCameraHook>();
        _hook.hideFlags = HideFlags.HideAndDontSave;
        _hook.Initialize(camera);
    }

    public void Prepare(
        Camera camera,
        DxrOptions options,
        RayTracingAccelerationStructure accelerationStructure,
        Cubemap? skyCubemap)
    {
        if (_camera != camera)
            return;

        int sourceWidth = Math.Max(1, camera.pixelWidth);
        int sourceHeight = Math.Max(1, camera.pixelHeight);
        int width = Math.Max(1, Mathf.CeilToInt(sourceWidth * options.RenderScale));
        int height = Math.Max(1, Mathf.CeilToInt(sourceHeight * options.RenderScale));
        EnsureTargets(width, height, options.DiagnosticLogging);
        if (_reflectionTexture == null || _metadataTexture == null)
            return;

        bool renderIntoTexture = DxrCameraFramePolicy.RendersIntoTexture(
            camera.targetTexture != null,
            camera.forceIntoRenderTexture);
        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, renderIntoTexture);
        Matrix4x4 inverseProjection = gpuProjection.inverse;
        Vector4 uvToClip = renderIntoTexture
            ? new Vector4(2f, 2f, -1f, -1f)
            : new Vector4(2f, -2f, -1f, 1f);

        _compositeMaterial.SetFloat("_SmoothnessThreshold", options.SmoothnessThreshold);
        _compositeMaterial.SetInt("_DebugView", (int)options.DebugView);
        _compositeMaterial.SetVector(
            "_DxrTextureSize",
            new Vector4(width, height, 1f / width, 1f / height));
        _compositeMaterial.SetMatrix("_DxrCameraInverseProjection", inverseProjection);
        _compositeMaterial.SetMatrix("_DxrCameraToWorld", camera.cameraToWorldMatrix);
        _compositeMaterial.SetVector("_DxrCameraOrigin", camera.transform.position);
        _compositeMaterial.SetVector("_DxrUvToClip", uvToClip);

        _commandBuffer.Clear();
        _commandBuffer.BeginSample(DispatchSampleName);
        _commandBuffer.SetRayTracingShaderPass(_rayTracingShader, CapturePass);
        _commandBuffer.SetRayTracingAccelerationStructure(_rayTracingShader, "_AccelerationStructure", accelerationStructure);
        _commandBuffer.SetRayTracingTextureParam(_rayTracingShader, "_Output", _reflectionTexture);
        _commandBuffer.SetRayTracingTextureParam(_rayTracingShader, "_OutputMetadata", _metadataTexture);
        _commandBuffer.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraDepthTexture",
            new RenderTargetIdentifier(BuiltinRenderTextureType.Depth));
        _commandBuffer.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraGBufferTexture1",
            new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer1));
        _commandBuffer.SetRayTracingTextureParam(
            _rayTracingShader,
            "_CameraGBufferTexture2",
            new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer2));
        _commandBuffer.SetRayTracingTextureParam(_rayTracingShader, "_SkyCubemap", skyCubemap ?? _fallbackSky);
        _commandBuffer.SetRayTracingMatrixParam(_rayTracingShader, "_DxrCameraInverseProjection", inverseProjection);
        _commandBuffer.SetRayTracingMatrixParam(_rayTracingShader, "_DxrCameraToWorld", camera.cameraToWorldMatrix);
        _commandBuffer.SetRayTracingVectorParam(
            _rayTracingShader,
            "_DxrSourceSize",
            new Vector4(sourceWidth, sourceHeight, 1f / sourceWidth, 1f / sourceHeight));
        _commandBuffer.SetRayTracingVectorParam(_rayTracingShader, "_DxrCameraOrigin", camera.transform.position);
        _commandBuffer.SetRayTracingVectorParam(_rayTracingShader, "_DxrUvToClip", uvToClip);
        _commandBuffer.SetRayTracingFloatParam(_rayTracingShader, "_MaxRayDistance", options.MaxRayDistance);
        _commandBuffer.SetRayTracingFloatParam(_rayTracingShader, "_SmoothnessThreshold", options.SmoothnessThreshold);
        _commandBuffer.SetRayTracingIntParam(_rayTracingShader, "_FrameIndex", _frameIndex++);
        _commandBuffer.DispatchRays(_rayTracingShader, RayGenerationName, (uint)width, (uint)height, 1, camera);
        _commandBuffer.EndSample(DispatchSampleName);

        _commandBuffer.BeginSample(CompositeSampleName);
        _commandBuffer.SetGlobalTexture("_DxrReflectionTexture", _reflectionTexture);
        _commandBuffer.SetGlobalTexture("_DxrReflectionMetadata", _metadataTexture);
        _commandBuffer.GetTemporaryRT(
            OriginalFrameId,
            sourceWidth,
            sourceHeight,
            0,
            FilterMode.Bilinear,
            RenderTextureFormat.ARGBHalf);
        _commandBuffer.Blit(BuiltinRenderTextureType.CameraTarget, OriginalFrameId);
        _commandBuffer.Blit(OriginalFrameId, BuiltinRenderTextureType.CameraTarget, _compositeMaterial, 0);
        _commandBuffer.ReleaseTemporaryRT(OriginalFrameId);
        _commandBuffer.EndSample(CompositeSampleName);
    }

    public void Suspend() => _commandBuffer.Clear();

    public void Dispose()
    {
        DetachCamera();
        ReleaseTargets();
        _commandBuffer.Release();
        UnityEngine.Object.Destroy(_compositeMaterial);
        UnityEngine.Object.Destroy(_fallbackSky);
    }

    private void EnsureTargets(int width, int height, bool diagnostics)
    {
        if (_reflectionTexture != null &&
            _metadataTexture != null &&
            _reflectionTexture.width == width &&
            _reflectionTexture.height == height)
        {
            return;
        }

        ReleaseTargets();
        _reflectionTexture = CreateTarget("[ZeepCentraal DXR] Reflections", width, height, RenderTextureFormat.ARGBHalf);
        _metadataTexture = CreateTarget("[ZeepCentraal DXR] Metadata", width, height, RenderTextureFormat.RGHalf);
        if (diagnostics)
            _logger.LogInfo($"DXR render targets created: {width}x{height} (reflection ARGBHalf + metadata RGHalf).");
    }

    private void DetachCamera()
    {
        _commandBuffer.Clear();
        if (_camera != null)
        {
            _camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _commandBuffer);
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
        ReleaseTarget(ref _reflectionTexture);
        ReleaseTarget(ref _metadataTexture);
    }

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
