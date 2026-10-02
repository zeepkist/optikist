// Managed stand-ins exercise ownership and scheduling without executing Unity native code.
using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityEngine
{
    public class Object
    {
        private static int _nextId;
        private readonly int _id = Interlocked.Increment(ref _nextId);
        public bool Destroyed;
        public static Action? BeforeInstantiate;
        public int GetInstanceID() => _id;
        public static void Destroy(Object value) => value.Destroyed = true;
        public static ParticleBase Instantiate(ParticleBase prefab, Transform parent)
        {
            BeforeInstantiate?.Invoke();
            return new ParticleBase();
        }
    }
    public class Transform { }
    public class GameObject : Object
    {
        public string name = string.Empty;
        public readonly Transform transform = new();
        public T AddComponent<T>() where T : Component, new() => new T();
    }
    public class Component : Object
    {
        public readonly GameObject gameObject = new();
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
    public class Renderer : Component
    {
        private Material? _material = new();
        public int Assignments;
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public Material sharedMaterial { get => _material!; set { _material = value; Assignments++; } }
        public Material material => _material!;
    }
    public class MeshRenderer : Renderer { }
    public static class Time { public static int frameCount; }
    public static class Random { public static int Range(int min, int max) => min; }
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
public sealed class PlayerManager
{
    public static PlayerManager? Instance;
    public readonly SettingsContainer instellingen = new();
    public sealed class SettingsContainer { public readonly ParticleSettings Settings = new(); }
    public sealed class ParticleSettings { public bool particles = true; public bool disable_otherplayer_particles; }
}

namespace ZeepCentraal.Optikist
{
    internal static class PerformanceRuntime
    {
        public static bool Active = true;
        public static PerformanceOptions Options = new();
        public static readonly TestLogger Logger = new();
        internal sealed class TestLogger { public void LogWarning(string message) { } }
    }
}
