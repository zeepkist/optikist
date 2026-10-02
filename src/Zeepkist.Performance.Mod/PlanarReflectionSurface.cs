using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist;

// Opt-in surface. Add to a flat MeshRenderer; LocalNormal describes its visible reflecting side.
public sealed class PlanarReflectionSurface : MonoBehaviour
{
    public Vector3 LocalNormal = Vector3.up;
    [Range(0, 1)] public float Strength = 0.9f;
    public int MaterialIndex;
    public float MaxDistance = 80f;
    internal MeshRenderer? Surface;
    internal MeshFilter? Mesh;
    private void OnEnable()
    {
        Surface = GetComponent<MeshRenderer>(); Mesh = GetComponent<MeshFilter>();
        if (Surface != null && Mesh != null) PlanarReflectionRuntime.Register(this);
    }
    private void OnDisable() => PlanarReflectionRuntime.Unregister(this);
}

internal static class PlanarReflectionRuntime
{
    private static readonly List<PlanarReflectionSurface> Surfaces = new List<PlanarReflectionSurface>(16);
    private static readonly Plane[] Planes = new Plane[6];
    private static Camera? _main, _mirror;
    private static PlanarReflectionSurface? _captured;
    private static RenderTexture? _texture;
    private static Material? _material;
    private static AssetBundle? _bundle;
    private static CommandBuffer? _commands;
    private static Matrix4x4 _projection;
    private static double _lastCapture = double.NegativeInfinity;
    private static int _lastFrame = -1;
    private static bool _subscribed, _rendering, _failed;
    internal static int Captures { get; private set; }
    internal static int EligibleSurfaces { get; private set; }
    internal static string SelectedName => _captured == null ? "none" : _captured.name;
    internal static string Status { get; private set; } = "disabled";
    private static void SetStatus(string value)
    {
        if (Status == value) return;
        Status = value; PerformanceRuntime.Logger.LogInfo("Planar mirrors: " + value);
    }

    public static void Initialize()
    {
        if (_subscribed) return;
        Camera.onPreCull += BeforeCamera; _subscribed = true;
    }
    public static void Register(PlanarReflectionSurface surface)
    {
        if (Surfaces.Contains(surface)) return;
        if (Surfaces.Count >= 16) { PerformanceRuntime.Logger.LogWarning("Planar mirror limit reached (16)."); return; }
        Surfaces.Add(surface);
    }
    public static void Unregister(PlanarReflectionSurface surface)
    {
        Surfaces.Remove(surface);
        if (ReferenceEquals(_captured, surface)) { _captured = null; _commands?.Clear(); }
    }

    private static void BeforeCamera(Camera camera)
    {
        if (_rendering) return;
        if (_failed || !PerformanceRuntime.Active || !PerformanceRuntime.Options.EnablePlanarReflections ||
            ReflectionSuppressionApi.IsSuppressed || PlayerManager.Instance == null ||
            !ReferenceEquals(camera, PlayerManager.Instance.cameraPlayer1) || camera.stereoEnabled)
        {
            _commands?.Clear(); EligibleSurfaces = 0;
            if (!PerformanceRuntime.Options.EnablePlanarReflections || !PerformanceRuntime.Active) SetStatus("disabled");
            else if (_failed) SetStatus("bundle or capture failure; cubemap fallback");
            else if (ReflectionSuppressionApi.IsSuppressed) SetStatus("externally suppressed");
            else if (camera.stereoEnabled) SetStatus("stereo unsupported; cubemap fallback");
            return;
        }
        try
        {
            EnsureShader(); // Report missing bundle even when no surfaces are registered.
            EligibleSurfaces = 0;
            GeometryUtility.CalculateFrustumPlanes(camera, Planes);
            PlanarReflectionSurface? best = null; float distance = float.MaxValue;
            for (int index = Surfaces.Count - 1; index >= 0; index--)
            {
                var surface = Surfaces[index];
                if (surface == null) { Surfaces.RemoveAt(index); continue; }
                if (surface.Surface == null || surface.Mesh == null || surface.Mesh.sharedMesh == null ||
                    !surface.isActiveAndEnabled || !surface.Surface.enabled || surface.Surface.forceRenderingOff ||
                    (camera.cullingMask & (1 << surface.gameObject.layer)) == 0 ||
                    !GeometryUtility.TestPlanesAABB(Planes, surface.Surface.bounds)) continue;
                Vector3 normal = surface.transform.TransformDirection(surface.LocalNormal).normalized;
                Vector3 delta = camera.transform.position - surface.transform.position;
                float squared = delta.sqrMagnitude;
                if (normal.sqrMagnitude < 0.5f || Vector3.Dot(delta, normal) <= 0.05f ||
                    squared > surface.MaxDistance * surface.MaxDistance || squared >= distance ||
                    surface.MaterialIndex < 0 || surface.MaterialIndex >= surface.Mesh.sharedMesh.subMeshCount) continue;
                EligibleSurfaces++; best = surface; distance = squared;
            }
            if (best == null) { _commands?.Clear(); SetStatus("no eligible surfaces"); return; }
            EnsureResources(camera);
            if (_lastFrame != Time.frameCount &&
                (!ReferenceEquals(_captured, best) || Time.realtimeSinceStartup - _lastCapture >= 1.0 / 30))
            {
                Capture(camera, best); _captured = best;
                _lastCapture = Time.realtimeSinceStartup; _lastFrame = Time.frameCount; Captures++;
            }
            SetStatus("planar capture available");
            _commands!.Clear();
            // Reusing another surface's capture would project reflections onto the wrong plane.
            if (!ReferenceEquals(_captured, best)) return;
            _material!.SetTexture("_MainTex", _texture);
            _material.SetMatrix("_PlanarViewProjection", _projection);
            _material.SetFloat("_Strength", Mathf.Clamp01(best.Strength));
            _commands.DrawMesh(best.Mesh!.sharedMesh, best.transform.localToWorldMatrix, _material, best.MaterialIndex, 0);
        }
        catch (Exception exception)
        {
            Reset(); _failed = true;
            PerformanceRuntime.Logger.LogWarning($"Planar reflections disabled: {exception.Message}");
            SetStatus(exception.Message + "; cubemap fallback");
        }
    }

    private static void EnsureShader()
    {
        if (_material == null)
        {
            string path = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, "ZeepCentraal.Optikist.reflections");
            _bundle = AssetBundle.LoadFromFile(path);
            Shader shader = _bundle == null ? null! : _bundle.LoadAsset<Shader>("Assets/PlanarComposite.shader");
            if (shader == null || !shader.isSupported) throw new NotSupportedException("Planar shader bundle absent or unsupported.");
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
    }
    private static void EnsureResources(Camera camera)
    {
        EnsureShader();
        if (_mirror == null)
        {
            var owner = new GameObject("Optikist Planar Camera") { hideFlags = HideFlags.HideAndDontSave };
            _mirror = owner.AddComponent<Camera>(); _mirror.enabled = false;
        }
        var format = camera.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
        if (_texture == null || _texture.format != format)
        {
            if (_texture != null) UnityEngine.Object.Destroy(_texture);
            if (!SystemInfo.SupportsRenderTextureFormat(format)) throw new NotSupportedException("Planar texture format unavailable.");
            _texture = new RenderTexture(512, 512, 24, format)
            { hideFlags = HideFlags.HideAndDontSave, name = "Optikist Planar Buffer", filterMode = FilterMode.Bilinear };
            if (!_texture.Create()) throw new InvalidOperationException("Planar texture creation failed.");
            _captured = null;
        }
        if (!ReferenceEquals(_main, camera))
        {
            if (_main != null && _commands != null) _main.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _commands);
            _commands?.Dispose(); _main = camera;
            _commands = new CommandBuffer { name = "Optikist Planar Mirror" };
            _main.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _commands);
        }
    }

    private static void Capture(Camera source, PlanarReflectionSurface surface)
    {
        var mirror = _mirror!;
        Vector3 normal = surface.transform.TransformDirection(surface.LocalNormal).normalized;
        Vector3 point = surface.transform.position;
        var plane = new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, point));
        Matrix4x4 reflection = PlanarReflectionMath.ReflectionMatrix(plane);
        mirror.CopyFrom(source); mirror.enabled = false; mirror.targetTexture = _texture;
        mirror.useOcclusionCulling = false; mirror.depthTextureMode = DepthTextureMode.None;
        mirror.clearFlags = CameraClearFlags.Skybox;
        var sky = mirror.GetComponent<Skybox>() ?? mirror.gameObject.AddComponent<Skybox>();
        var originalSky = source.GetComponent<Skybox>();
        sky.material = originalSky != null && originalSky.enabled ? originalSky.material : RenderSettings.skybox;
        mirror.transform.position = reflection.MultiplyPoint(source.transform.position);
        mirror.worldToCameraMatrix = source.worldToCameraMatrix * reflection;
        Vector3 viewPoint = mirror.worldToCameraMatrix.MultiplyPoint(point + normal * 0.05f);
        Vector3 viewNormal = mirror.worldToCameraMatrix.MultiplyVector(normal).normalized;
        mirror.projectionMatrix = source.CalculateObliqueMatrix(new Vector4(viewNormal.x, viewNormal.y, viewNormal.z, -Vector3.Dot(viewPoint, viewNormal)));
        _projection = GL.GetGPUProjectionMatrix(mirror.projectionMatrix, true) * mirror.worldToCameraMatrix;
        bool previousCulling = GL.invertCulling; bool previousHidden = surface.Surface!.forceRenderingOff;
        try
        {
            _rendering = true; surface.Surface.forceRenderingOff = true;
            GL.invertCulling = !previousCulling; mirror.Render();
        }
        finally { GL.invertCulling = previousCulling; surface.Surface.forceRenderingOff = previousHidden; _rendering = false; }
    }

    public static void Reset()
    {
        if (_main != null && _commands != null) _main.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _commands);
        _commands?.Dispose(); _commands = null; _main = null; _captured = null;
        if (_mirror != null) UnityEngine.Object.Destroy(_mirror.gameObject);
        if (_texture != null) UnityEngine.Object.Destroy(_texture);
        if (_material != null) UnityEngine.Object.Destroy(_material);
        if (_bundle != null) _bundle.Unload(true);
        _mirror = null; _texture = null; _material = null; _bundle = null; _failed = false;
        _lastCapture = double.NegativeInfinity; _lastFrame = -1;
        EligibleSurfaces = 0; SetStatus("disabled");
    }
    public static void Shutdown()
    {
        if (_subscribed) Camera.onPreCull -= BeforeCamera;
        _subscribed = false; Reset(); Surfaces.Clear();
    }
}
