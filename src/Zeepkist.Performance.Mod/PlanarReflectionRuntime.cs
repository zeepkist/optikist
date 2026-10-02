using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

internal static class PlanarReflectionRuntime
{
    private static readonly List<PlanarCandidate> Surfaces = new List<PlanarCandidate>(16);
    private static readonly List<PlanarCandidate> Candidates = new List<PlanarCandidate>(32), Automatic = new List<PlanarCandidate>(16);
    private static readonly Plane[] Planes = new Plane[6];
    private static Camera? _main, _mirror;
    private static PlanarCandidate? _captured;
    private static RenderTexture? _texture, _mask;
    private static Material? _material;
    private static Shader? _hybridShader;
    private static AssetBundle? _bundle;
    private static CommandBuffer? _prepare, _fallback;
    private static Matrix4x4 _captureViewProjection, _captureSurfaceMatrix, _captureCameraProjection;
    private static Vector4 _capturePlane;
    private static Mesh? _captureMesh;
    private static double _lastCapture = double.NegativeInfinity;
    private static int _lastFrame = -1, _preparedFrame = -1, _readyFrame = -1;
    private static bool _subscribed, _rendering, _failed;
    private static readonly int ColorCopy = Shader.PropertyToID("_OptikistPlanarColorCopy");
    internal static int Captures { get; private set; }
    internal static int EligibleSurfaces { get; private set; }
    internal static double CaptureAgeMs => _readyFrame < 0 ? double.NaN : Math.Max(0, (Time.realtimeSinceStartup - _lastCapture) * 1000);
    internal static string SelectedName => _readyFrame < 0 || _captured == null || _captured.Renderer == null ? "none" : _captured.Renderer.name;
    internal static ReflectionFallbackReason FallbackReason { get; private set; } = ReflectionFallbackReason.Disabled;
    internal static string Status { get; private set; } = "disabled";
    private static void SetStatus(string value, ReflectionFallbackReason reason = ReflectionFallbackReason.None)
    {
        if (Status == value) return;
        Status = value; FallbackReason = reason; PerformanceRuntime.Logger.LogInfo("Planar mirrors: " + value);
    }
    public static void Initialize()
    {
        if (_subscribed) return;
        Camera.onPreCull += BeforeCamera; Camera.onPreRender += BeforeRender; _subscribed = true;
    }
    internal static void TickStatus()
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections)
        { ClearCommands(); EligibleSurfaces = 0; SetStatus("disabled", ReflectionFallbackReason.Disabled); }
        else if (PlayerManager.Instance == null || PlayerManager.Instance.cameraPlayer1 == null || !PlayerManager.Instance.cameraPlayer1.isActiveAndEnabled)
        { ClearCommands(); EligibleSurfaces = 0; SetStatus("waiting for gameplay camera", ReflectionFallbackReason.WaitingCamera); }
    }
    public static void Register(PlanarReflectionSurface surface)
    {
        if (Surfaces.Exists(candidate => ReferenceEquals(candidate.Manual, surface))) return;
        if (Surfaces.Count >= 16) { PerformanceRuntime.Logger.LogWarning("Planar mirror limit reached (16)."); return; }
        Surfaces.Add(new PlanarCandidate { Manual = surface, Renderer = surface.Surface!, SourceMesh = surface.Mesh!.sharedMesh,
            DrawMesh = surface.Mesh.sharedMesh, LocalNormal = surface.LocalNormal, LocalPoint = surface.LocalPlanePoint,
            MaterialIndex = surface.MaterialIndex, DrawSubmesh = surface.MaterialIndex, LocalBounds = surface.Mesh.sharedMesh.bounds });
    }
    public static void Unregister(PlanarReflectionSurface surface)
    {
        Surfaces.RemoveAll(candidate => ReferenceEquals(candidate.Manual, surface));
        if (_captured != null && ReferenceEquals(_captured.Manual, surface)) { _captured = null; ClearCommands(); }
    }
    internal static void Invalidate(Mesh mesh)
    {
        if (_captured != null && _captured.SourceMesh == mesh) { _captured = null; ClearCommands(); }
    }
    private static void BeforeRender(Camera camera)
    {
        if (_material != null && ReferenceEquals(camera, _main) && _readyFrame == Time.frameCount)
            _material.SetMatrix("_OptikistInverseViewProjection", (GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix).inverse);
    }
    internal static Shader? PrepareForSsr(Camera camera)
    {
        BeforeCamera(camera);
        if (_readyFrame != Time.frameCount || !ReferenceEquals(camera, _main)) return null;
        _fallback?.Clear(); // Enhanced SSR composite owns all reflection contributions for this camera.
        return _hybridShader;
    }
    private static void BeforeCamera(Camera camera)
    {
        if (_rendering) return;
        if (PlayerManager.Instance == null || !ReferenceEquals(camera, PlayerManager.Instance.cameraPlayer1)) return;
        if (_failed || !PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections || ReflectionSuppressionApi.IsSuppressed)
        {
            ClearCommands(); EligibleSurfaces = 0;
            if (!PerformanceRuntime.Options.EnablePlanarReflections || !PerformanceRuntime.Active) SetStatus("disabled", ReflectionFallbackReason.Disabled);
            else if (!_failed) SetStatus("externally suppressed", ReflectionFallbackReason.Suppressed);
            return;
        }
        if (camera.stereoEnabled || camera.actualRenderingPath != RenderingPath.DeferredShading || camera.rect != new Rect(0, 0, 1, 1))
        { ClearCommands(); SetStatus("fullscreen deferred camera required; cubemap fallback", ReflectionFallbackReason.UnsupportedCamera); return; }
        if (_preparedFrame == Time.frameCount && ReferenceEquals(camera, _main)) return;
        try
        {
            EnsureShaders(); GeometryUtility.CalculateFrustumPlanes(camera, Planes);
            Candidates.Clear(); Automatic.Clear(); Candidates.AddRange(Surfaces);
            AutomaticPlanarDiscovery.Collect(camera, Planes, Automatic); Candidates.AddRange(Automatic);
            PlanarCandidate? best = null; float bestScore = 0, retainedScore = 0;
            EligibleSurfaces = 0;
            Matrix4x4 viewProjection = camera.projectionMatrix * camera.worldToCameraMatrix;
            foreach (var surface in Candidates)
            {
                if (surface.Manual != null)
                {
                    if (!surface.Manual.isActiveAndEnabled || surface.Manual.Mesh == null || surface.Manual.Mesh.sharedMesh == null) continue;
                    surface.DrawMesh = surface.SourceMesh = surface.Manual.Mesh.sharedMesh;
                    surface.LocalNormal = surface.Manual.LocalNormal; surface.LocalPoint = surface.Manual.LocalPlanePoint;
                    surface.DrawSubmesh = surface.MaterialIndex = surface.Manual.MaterialIndex; surface.LocalBounds = surface.SourceMesh.bounds;
                }
                if (surface.Renderer == null || surface.DrawMesh == null || surface.SourceMesh == null || (surface.Manual == null && (surface.Filter == null || surface.Filter.sharedMesh != surface.SourceMesh)) || !surface.Renderer.enabled ||
                    surface.Renderer.forceRenderingOff || !surface.Renderer.gameObject.activeInHierarchy ||
                    (camera.cullingMask & (1 << surface.Renderer.gameObject.layer)) == 0 ||
                    surface.DrawSubmesh < 0 || surface.DrawSubmesh >= surface.DrawMesh.subMeshCount ||
                    !PlanarReflectionMath.Finite(surface.MaxDistance) || surface.MaxDistance <= 0 || !PlanarReflectionMath.Finite(surface.Strength) ||
                    !PlanarReflectionMath.WorldPlane(surface.Transform.localToWorldMatrix, surface.LocalPoint, surface.LocalNormal, out var plane)) continue;
                var bounds = AutomaticPlanarDiscovery.WorldBounds(surface.Transform.localToWorldMatrix, surface.LocalBounds);
                if (!GeometryUtility.TestPlanesAABB(Planes, bounds) || bounds.SqrDistance(camera.transform.position) > surface.MaxDistance * surface.MaxDistance ||
                    Vector3.Dot(new Vector3(plane.x, plane.y, plane.z), camera.transform.position) + plane.w <= 0.05f) continue;
                EligibleSurfaces++;
                float area = PlanarReflectionMath.ProjectedArea(viewProjection, bounds);
                float score = area / (1 + bounds.SqrDistance(camera.transform.position) * 0.0001f);
                if (ReferenceEquals(surface, _captured)) retainedScore = score;
                if (score > bestScore) { bestScore = score; best = surface; }
            }
            if (_captured != null && PlanarReflectionPolicy.RetainSelection(retainedScore, bestScore)) best = _captured;
            if (best == null) { ClearCommands(); SetStatus("no eligible surfaces", ReflectionFallbackReason.NoSurfaces); return; }
            EnsureResources(camera); _preparedFrame = Time.frameCount;
            var matrix = best.Transform.localToWorldMatrix;
            PlanarReflectionMath.WorldPlane(matrix, best.LocalPoint, best.LocalNormal, out var currentPlane);
            var stableProjection = camera.nonJitteredProjectionMatrix;
            bool valid = ReferenceEquals(_captured, best) && _captureMesh == best.SourceMesh && _captureSurfaceMatrix == matrix &&
                _capturePlane == currentPlane && _captureCameraProjection == stableProjection;
            if (PlanarReflectionPolicy.CaptureDue(Time.frameCount, _lastFrame, Time.realtimeSinceStartup, _lastCapture))
            {
                Capture(camera, best, currentPlane); _captured = best; _captureMesh = best.SourceMesh; _captureSurfaceMatrix = matrix;
                _capturePlane = currentPlane; _captureCameraProjection = stableProjection;
                _lastCapture = Time.realtimeSinceStartup; _lastFrame = Time.frameCount; Captures++; valid = true;
            }
            if (!valid) { ClearCommands(); SetStatus("awaiting capture; cubemap fallback", ReflectionFallbackReason.WaitingCapture); return; }
            QueueComposition(camera, best, currentPlane); SetStatus("planar capture available");
        }
        catch (Exception exception)
        {
            Reset(); _failed = true; SetStatus(exception.Message + "; cubemap fallback", exception is NotSupportedException && exception.Message.StartsWith("reflection bundle", StringComparison.Ordinal) ? ReflectionFallbackReason.MissingBundle : ReflectionFallbackReason.RuntimeFailure);
        }
    }
    private static void EnsureShaders()
    {
        if (_material != null) return;
        string path = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, "ZeepCentraal.Optikist.reflections");
        _bundle = AssetBundle.LoadFromFile(path);
        var shader = _bundle == null ? null : _bundle.LoadAsset<Shader>("Assets/PlanarComposite.shader");
        _hybridShader = _bundle == null ? null : _bundle.LoadAsset<Shader>("Assets/Vendor/ScreenSpaceReflections.shader");
        if (shader == null || !shader.isSupported || shader.passCount != 2 || _hybridShader == null || !_hybridShader.isSupported || _hybridShader.passCount != 4)
            throw new NotSupportedException("reflection bundle absent, outdated or unsupported");
        _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
    }
    private static void EnsureResources(Camera camera)
    {
        if (_mirror == null)
        {
            var owner = new GameObject("Optikist Planar Camera") { hideFlags = HideFlags.HideAndDontSave };
            _mirror = owner.AddComponent<Camera>(); _mirror.enabled = false;
        }
        var format = camera.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
        if (_texture == null || _texture.format != format)
        {
            if (_texture != null) UnityEngine.Object.Destroy(_texture);
            if (!SystemInfo.SupportsRenderTextureFormat(format)) throw new NotSupportedException("planar texture format unavailable");
            _texture = new RenderTexture(512, 512, 24, format)
            { hideFlags = HideFlags.HideAndDontSave, name = "Optikist Planar Buffer", filterMode = FilterMode.Trilinear, useMipMap = true, autoGenerateMips = false };
            if (!_texture.Create()) throw new InvalidOperationException("planar texture creation failed");
            _captured = null;
        }
        if (_mask == null || _mask.width != camera.scaledPixelWidth || _mask.height != camera.scaledPixelHeight)
        {
            if (_mask != null) UnityEngine.Object.Destroy(_mask);
            _mask = new RenderTexture(camera.scaledPixelWidth, camera.scaledPixelHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            { hideFlags = HideFlags.HideAndDontSave, name = "Optikist Planar Mask", filterMode = FilterMode.Point };
            if (!_mask.Create()) throw new InvalidOperationException("planar mask creation failed");
        }
        if (ReferenceEquals(_main, camera)) return;
        DetachCommands(); _main = camera; _captured = null;
        _prepare = new CommandBuffer { name = "Optikist Planar Mask" }; _fallback = new CommandBuffer { name = "Optikist Planar Composite" };
        camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _prepare);
        camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, _fallback);
    }
    private static void QueueComposition(Camera camera, PlanarCandidate surface, Vector4 plane)
    {
        _readyFrame = Time.frameCount; _prepare!.Clear(); _fallback!.Clear();
        _prepare.BeginSample("Optikist Planar Mask");
        _prepare.SetRenderTarget(_mask!, BuiltinRenderTextureType.Depth); _prepare.ClearRenderTarget(false, true, Color.clear);
        _material!.SetFloat("_OptikistSurfaceStrength", Mathf.Clamp01(surface.Strength));
        _material.SetFloat("_OptikistMinimumSmoothness", surface.Manual == null ? 0.9f : 0);
        _material.SetVector("_OptikistSurfacePlane", plane);
        _material.SetMatrix("_OptikistInverseViewProjection", (GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix).inverse);
        _prepare.DrawMesh(surface.DrawMesh, surface.Transform.localToWorldMatrix, _material, surface.DrawSubmesh, 0);
        _prepare.SetGlobalTexture("_OptikistPlanarMask", _mask!); _prepare.SetGlobalTexture("_OptikistPlanarTexture", _texture!);
        _prepare.SetGlobalMatrix("_OptikistPlanarViewProjection", _captureViewProjection);
        _prepare.SetGlobalVector("_OptikistPlanarNormal", new Vector4(plane.x, plane.y, plane.z, 0));
        _prepare.SetGlobalFloat("_OptikistPlanarMaxMip", _texture!.mipmapCount - 1); _prepare.SetGlobalFloat("_OptikistPlanarReady", 1);
        _prepare.SetRenderTarget(BuiltinRenderTextureType.CameraTarget); _prepare.EndSample("Optikist Planar Mask");
        _fallback.BeginSample("Optikist Planar Composite");
        _fallback.GetTemporaryRT(ColorCopy, camera.scaledPixelWidth, camera.scaledPixelHeight, 0, FilterMode.Bilinear,
            camera.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32);
        _fallback.Blit(BuiltinRenderTextureType.CameraTarget, ColorCopy); _fallback.Blit(ColorCopy, BuiltinRenderTextureType.CameraTarget, _material, 1);
        _fallback.ReleaseTemporaryRT(ColorCopy); _fallback.EndSample("Optikist Planar Composite");
    }
    private static void Capture(Camera source, PlanarCandidate surface, Vector4 plane)
    {
        var mirror = _mirror!; var normal = new Vector3(plane.x, plane.y, plane.z);
        Vector3 point = surface.Transform.TransformPoint(surface.LocalPoint); Matrix4x4 reflection = PlanarReflectionMath.ReflectionMatrix(plane);
        mirror.CopyFrom(source); mirror.enabled = false; mirror.targetTexture = _texture; mirror.rect = new Rect(0, 0, 1, 1);
        mirror.useOcclusionCulling = false; mirror.depthTextureMode = DepthTextureMode.None;
        mirror.clearFlags = source.clearFlags;
        var sky = mirror.GetComponent<Skybox>();
        if (sky == null) sky = mirror.gameObject.AddComponent<Skybox>();
        var originalSky = source.GetComponent<Skybox>();
        sky.material = originalSky != null && originalSky.enabled ? originalSky.material : RenderSettings.skybox;
        mirror.transform.position = reflection.MultiplyPoint(source.transform.position);
        mirror.worldToCameraMatrix = source.worldToCameraMatrix * reflection;
        Vector3 viewPoint = mirror.worldToCameraMatrix.MultiplyPoint(point + normal * 0.05f);
        Vector3 viewNormal = mirror.worldToCameraMatrix.MultiplyVector(normal).normalized;
        mirror.projectionMatrix = source.CalculateObliqueMatrix(new Vector4(viewNormal.x, viewNormal.y, viewNormal.z, -Vector3.Dot(viewPoint, viewNormal)));
        _captureViewProjection = GL.GetGPUProjectionMatrix(mirror.projectionMatrix, true) * mirror.worldToCameraMatrix;
        bool previousCulling = GL.invertCulling, previousHidden = surface.Renderer.forceRenderingOff;
        try
        {
            UnityEngine.Profiling.Profiler.BeginSample("Optikist Planar Capture");
            _rendering = true; if (surface.Manual != null) surface.Renderer.forceRenderingOff = true;
            GL.invertCulling = !previousCulling; mirror.Render(); _texture!.GenerateMips();
        }
        finally { GL.invertCulling = previousCulling; surface.Renderer.forceRenderingOff = previousHidden; _rendering = false; UnityEngine.Profiling.Profiler.EndSample(); }
    }
    private static void ClearCommands()
    {
        if (_readyFrame < 0 && _preparedFrame < 0) return;
        _prepare?.Clear(); _fallback?.Clear(); _readyFrame = _preparedFrame = -1; Shader.SetGlobalFloat("_OptikistPlanarReady", 0);
    }
    private static void DetachCommands()
    {
        if (_main != null)
        {
            if (_prepare != null) _main.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _prepare);
            if (_fallback != null) _main.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, _fallback);
        }
        _prepare?.Dispose(); _fallback?.Dispose(); _prepare = _fallback = null;
    }
    public static void Reset()
    {
        ClearCommands(); DetachCommands(); _main = null; _captured = null;
        if (_mirror != null) UnityEngine.Object.Destroy(_mirror.gameObject);
        if (_texture != null) UnityEngine.Object.Destroy(_texture);
        if (_mask != null) UnityEngine.Object.Destroy(_mask);
        if (_material != null) UnityEngine.Object.Destroy(_material);
        if (_bundle != null) _bundle.Unload(true);
        _mirror = null; _texture = _mask = null; _material = null; _hybridShader = null; _bundle = null; _failed = false;
        // Keep global capture budget through toggles, camera changes and scene resets.
        _preparedFrame = -1; EligibleSurfaces = 0; SetStatus("disabled", ReflectionFallbackReason.Disabled);
    }
    public static void Shutdown()
    {
        if (_subscribed) { Camera.onPreCull -= BeforeCamera; Camera.onPreRender -= BeforeRender; }
        _subscribed = false; Reset(); Surfaces.Clear();
    }
}
