// Managed stand-ins exercise ownership and scheduling without executing Unity native code.
using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityEngine.SceneManagement
{
    public static class SceneManager
    {
        public static string? Requested;
        public static AsyncOperation LoadSceneAsync(string scene) { Requested = scene; return new(); }
    }
}

namespace UnityEngine
{
    public enum ThreadPriority { Low, Normal, High }
    public static class Application { public static ThreadPriority backgroundLoadingPriority; }
    public class AsyncOperation
    {
        public bool isDone;
        public event Action<AsyncOperation>? completed;
        public void Complete() { isDone = true; completed?.Invoke(this); }
    }
    public class Object
    {
        private static int _nextId;
        private readonly int _id = Interlocked.Increment(ref _nextId);
        public bool Destroyed;
        public static Action? BeforeInstantiate;
        public int GetInstanceID() => _id;
        public static T[] FindObjectsOfType<T>(bool includeInactive) => Array.Empty<T>();
        public static void DontDestroyOnLoad(Object value) { }
        public static void Destroy(Object value) => value.Destroyed = true;
        public static ParticleBase Instantiate(ParticleBase prefab, Transform parent)
        {
            BeforeInstantiate?.Invoke();
            return new ParticleBase();
        }
    }
    public class Transform
    {
        public Vector3 position;
        public GameObject gameObject = null!;
        public readonly List<Transform> Children = new();
        public int childCount => Children.Count;
        public Transform GetChild(int i) => Children[i];
    }
    public class GameObject : Object
    {
        public int layer;
        public Collider? Collider;
        public T? GetComponent<T>() where T : class => Collider as T;
        public GameObject() { transform.gameObject = this; }
        public GameObject(string value) : this() { name = value; }
        public string name = string.Empty;
        public HideFlags hideFlags;
        public readonly Transform transform = new();
        public T AddComponent<T>() where T : Component, new() => new T { gameObject = this };
    }
    public class Component : Object
    {
        public GameObject gameObject = new();
        public Transform transform => gameObject.transform;
        public bool isActiveAndEnabled = true;
        public T[] GetComponents<T>() => Array.Empty<T>();
    }
    public class MonoBehaviour : Component { public bool enabled; }
    public class Material : Object
    {
        public Material() { }
        public Material(Material original) { shader = original.shader; }
        public object? shader;
        public void CopyPropertiesFromMaterial(Material original) { }
    }
    public class Collider : Component { }
    public class Renderer : Component
    {
        public DisplayPlayerName? ParentName;
        public T? GetComponentInParent<T>(bool includeInactive) where T : class => ParentName as T;
        public Rendering.ShadowCastingMode shadowCastingMode;
        public bool receiveShadows;
        public Rendering.LightProbeUsage lightProbeUsage;
        public Rendering.ReflectionProbeUsage reflectionProbeUsage;
        public Transform probeAnchor = null!;
        public GameObject lightProbeProxyVolumeOverride = null!;
        public int lightmapIndex, realtimeLightmapIndex, sortingLayerID, sortingOrder;
        public Vector4 lightmapScaleOffset, realtimeLightmapScaleOffset;
        public Material[] sharedMaterials = Array.Empty<Material>();
        public void GetSharedMaterials(List<Material> materials) { materials.Clear(); materials.AddRange(sharedMaterials); }
        private readonly MaterialPropertyBlock _global = new();
        private readonly Dictionary<int, MaterialPropertyBlock> _indexed = new();
        public void GetPropertyBlock(MaterialPropertyBlock block) => block.Copy(_global);
        public void GetPropertyBlock(MaterialPropertyBlock block, int index)
        { if (_indexed.TryGetValue(index, out var stored)) block.Copy(stored); else block.Clear(); }
        public void SetPropertyBlock(MaterialPropertyBlock? block) { if (block == null) _global.Clear(); else _global.Copy(block); }
        public void SetPropertyBlock(MaterialPropertyBlock? block, int index)
        { if (block == null) _indexed.Remove(index); else { if (!_indexed.TryGetValue(index, out var stored)) _indexed[index] = stored = new(); stored.Copy(block); } }
        private Material? _material = new();
        public int Assignments;
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public Material sharedMaterial { get => _material!; set { _material = value; Assignments++; } }
        public Material material => _material!;
    }
    public class MeshRenderer : Renderer { }
    public class MaterialPropertyBlock
    {
        private readonly Dictionary<int, float> _values = new();
        public bool isEmpty => _values.Count == 0;
        public void Clear() => _values.Clear();
        public void Copy(MaterialPropertyBlock other) { Clear(); foreach (var pair in other._values) _values.Add(pair.Key, pair.Value); }
        public void SetFloat(int id, float value) => _values[id] = value;
        public float GetFloat(int id) => _values.TryGetValue(id, out float value) ? value : 0;
    }
    public struct Bounds { public bool Contains(Vector3 point) => true; public int Value; public Vector3 size, center; public static bool operator ==(Bounds left, Bounds right) => left.Value == right.Value; public static bool operator !=(Bounds left, Bounds right) => !(left == right); public override bool Equals(object? other) => other is Bounds bounds && this == bounds; public override int GetHashCode() => Value; }
    public class Mesh : Object { public int blendShapeCount; }
    public enum SkinQuality { Auto, Bone1, Bone2, Bone4 }
    public class SkinnedMeshRenderer : Renderer
    {
        public Mesh sharedMesh = null!;
        public Transform[] bones = Array.Empty<Transform>();
        public Transform rootBone = null!;
        public SkinQuality quality;
        public Bounds localBounds;
        public bool updateWhenOffscreen;
        private readonly Dictionary<int, float> _weights = new();
        public float GetBlendShapeWeight(int index) => _weights.TryGetValue(index, out float value) ? value : 0;
        public void SetBlendShapeWeight(int index, float value) => _weights[index] = value;
    }
    public struct Vector3 { public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; } public static Vector3 zero => default; public static Vector3 operator -(Vector3 left, Vector3 right) => new(left.x - right.x, left.y - right.y, left.z - right.z); }
    public struct Vector4
    {
        public float x, y, z, w;
        public static bool operator ==(Vector4 left, Vector4 right) => left.x == right.x && left.y == right.y && left.z == right.z && left.w == right.w;
        public static bool operator !=(Vector4 left, Vector4 right) => !(left == right);
        public override bool Equals(object? value) => value is Vector4 other && this == other;
        public override int GetHashCode() => HashCode.Combine(x, y, z, w);
    }
    public enum HideFlags { HideAndDontSave = 61 }
    public enum FilterMode { Trilinear }
    public enum RenderTextureFormat { ARGBHalf, ARGB32 }
    public enum ReflectionProbeClearFlags { Skybox, SolidColor }
    public struct Color { }
    public class Texture : Object { public int width; }
    public class RenderTexture : Texture
    {
        public RenderTexture(int width, int height, int depth, RenderTextureFormat format) { this.width = width; this.format = format; }
        public RenderTextureFormat format;
        public string name = string.Empty;
        public HideFlags hideFlags;
        public Rendering.TextureDimension dimension;
        public bool useMipMap, autoGenerateMips;
        public FilterMode filterMode;
        public bool Create() => true;
    }
    public class ReflectionProbe : Component
    {
        public Rendering.ReflectionProbeMode mode;
        public Rendering.ReflectionProbeRefreshMode refreshMode;
        public Rendering.ReflectionProbeTimeSlicingMode timeSlicingMode;
        public Vector3 size;
        public Vector3 center;
        public bool boxProjection;
        public Texture customBakedTexture = null!;
        public bool hdr, Finished;
        public int resolution = 128, cullingMask, RenderCalls;
        public float nearClipPlane, farClipPlane, shadowDistance;
        public ReflectionProbeClearFlags clearFlags;
        public Color backgroundColor;
        public RenderTexture? Target;
        public int RenderProbe(RenderTexture target) { Target = target; return ++RenderCalls; }
        public bool IsFinishedRendering(int renderId) => Finished;
    }
    public static class SystemInfo { public static bool SupportsRenderTextureFormat(RenderTextureFormat format) => true; }
    public static class Time { public static int frameCount; public static float realtimeSinceStartup; }
    public static class Random { public static int Range(int min, int max) => min; }
}

namespace UnityEngine.Rendering
{
    public enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly }
    public enum LightProbeUsage { Off, BlendProbes, UseProxyVolume }
    public enum ReflectionProbeUsage { Off, BlendProbes, BlendProbesAndSkybox, Simple }
    public enum TextureDimension { Cube }
    public enum ReflectionProbeMode { Baked, Realtime, Custom }
    public enum ReflectionProbeRefreshMode { OnAwake, EveryFrame, ViaScripting }
    public enum ReflectionProbeTimeSlicingMode { AllFacesAtOnce, IndividualFaces, NoTimeSlicing }
}

public sealed class DisplayPlayerName { }
public sealed class NetworkedZeepkistGhost
{
    public UnityEngine.Renderer[] Renderers = Array.Empty<UnityEngine.Renderer>();
    public void GetComponentsInChildren(bool includeInactive, List<UnityEngine.Renderer> results)
    {
        results.Clear();
        results.AddRange(Renderers);
    }
}

public sealed class GeneralParticles : UnityEngine.Component
{
    public enum ParticleType { Other, OnlineGhost }
    public ParticleType particleType;
    public int poolSize;
    public readonly List<ParticleBase> particlesPool = new();
    public readonly List<ParticleBase> particlePrefabs = new() { new ParticleBase() };
    private readonly List<int> freeParticles = new();
    private bool isPopulatingPool;
    private int populatingPoolCurrentI;
    private readonly UnityEngine.GameObject particleGameObject = new();
    public List<int> Free => freeParticles;
    public bool Populating => isPopulatingPool;
    public int Current => populatingPoolCurrentI;
    public void Begin() { isPopulatingPool = true; populatingPoolCurrentI = 0; }
    public void Suspend() { isPopulatingPool = false; particlesPool.Clear(); }
}
public sealed class ParticleBase : UnityEngine.Component
{
    public int poolIndex;
    public GeneralParticles particleSpawner = null!;
    public UnityEngine.Renderer rend = new();
    public UnityEngine.Renderer trail = new();
    public readonly List<UnityEngine.MeshRenderer> rends = new();
    public void DisableParticle() => ZeepCentraal.Optikist.ParticlePoolRuntime.Add(particleSpawner, poolIndex);
}
public sealed class CheckpointGlowController : UnityEngine.Component
{
    public UnityEngine.Renderer rend = new();
    private UnityEngine.Material? baseMaterial;
    private UnityEngine.Material? alteredMaterial;
    public void SetMaterials(UnityEngine.Material material) { baseMaterial = material; alteredMaterial = material; }
    public UnityEngine.Material? Base => baseMaterial;
    public UnityEngine.Material? Altered => alteredMaterial;
}
public sealed class PressAnyKeyToStartGame { public string nextLevel = "3D_MainMenu"; }
public sealed class PhotonZeepkist { public bool AreJoiningAFriend() => true; }
public sealed class PlayerManager
{
    public PhotonZeepkist? photoZeepkist;
    public static PlayerManager? Instance;
    public readonly SettingsContainer instellingen = new();
    public sealed class SettingsContainer { public readonly ParticleSettings Settings = new(); }
    public sealed class ParticleSettings { public bool particles = true; public bool disable_otherplayer_particles; }
}

namespace ZeepCentraal.Optikist
{
    internal static class ReflectionSuppressionApi { public static bool IsSuppressed => false; }
    internal static class PerformanceRuntime
    {
        public static bool Active = true;
        public static PerformanceOptions Options = new();
        public static readonly TestLogger Logger = new();
        internal sealed class TestLogger { public void LogWarning(string message) { } }
    }
}
