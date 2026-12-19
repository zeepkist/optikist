using System;
using System.Reflection;
using System.Collections;
using UnityEngine;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

[CollectionDefinition("Runtime patches", DisableParallelization = true)]
public sealed class RuntimePatchCollection { }

[Collection("Runtime patches")]
public sealed class RuntimePatchTests : IDisposable
{
    private readonly string? _previousGenerator = Environment.GetEnvironmentVariable("MONOMOD_DMD_TYPE");
    public RuntimePatchTests()
    {
        // HarmonyX 2.7's DynamicMethod generator predates .NET 8. Its Cecil generator supports this test host.
        Environment.SetEnvironmentVariable("MONOMOD_DMD_TYPE", "cecil");
        PerformanceRuntime.Active = true;
        PerformanceRuntime.Options = new PerformanceOptions();
        ParticlePoolRuntime.Shutdown();
        ParticlePoolRuntime.Prepare();
        ParticlePoolRuntime.Configure(true);
        PlayerManager.Instance = null;
        Time.frameCount++;
    }

    public void Dispose()
    {
        UnityEngine.Object.BeforeInstantiate = null;
        ParticlePoolRuntime.Shutdown();
        MaterialLifetimePatches.Shutdown();
        PlayerManager.Instance = null;
        Environment.SetEnvironmentVariable("MONOMOD_DMD_TYPE", _previousGenerator);
    }

    [Theory]
    [InlineData(false, true, true, false, null)]
    [InlineData(false, true, true, true, null)]
    [InlineData(true, true, true, false, "3D_MainMenu")]
    [InlineData(true, true, true, true, "Online Lobby")]
    [InlineData(true, false, true, false, null)]
    [InlineData(true, true, false, false, null)]
    public void IntroTransition(bool active, bool skip, bool animateIn, bool joining, string? destination)
    {
        PerformanceRuntime.Active = active;
        PerformanceRuntime.Options.SkipIntro = skip;
        PlayerManager.Instance = new PlayerManager { photoZeepkist = joining ? new PhotonZeepkist() : null };
        UnityEngine.SceneManagement.SceneManager.Requested = null;
        Assert.Equal(destination == null, SkipIntroPatch.Prefix(animateIn, new PressAnyKeyToStartGame()));
        Assert.Equal(destination, UnityEngine.SceneManagement.SceneManager.Requested);
    }

    [Fact]
    public void BootPriorityEndsOnCompletionAndRespectsExternalChanges()
    {
        Application.backgroundLoadingPriority = ThreadPriority.Low;
        var operation = new AsyncOperation();
        PerformanceRuntime.Active = false;
        BootLoadingPatch.Postfix(operation);
        Assert.Equal(ThreadPriority.Low, Application.backgroundLoadingPriority);
        PerformanceRuntime.Active = true;
        BootLoadingPatch.Postfix(operation);
        BootLoadingPatch.Postfix(operation);
        Assert.Equal(ThreadPriority.High, Application.backgroundLoadingPriority);
        operation.Complete();
        Assert.Equal(ThreadPriority.Low, Application.backgroundLoadingPriority);
        BootLoadingPatch.Postfix(new AsyncOperation());
        Application.backgroundLoadingPriority = ThreadPriority.Normal;
        BootLoadingPatch.Restore();
        Assert.Equal(ThreadPriority.Normal, Application.backgroundLoadingPriority);
    }

    [Fact]
    public void OldBootCompletionCannotRestoreOverANewerLoad()
    {
        Application.backgroundLoadingPriority = ThreadPriority.Low;
        var first = new AsyncOperation();
        BootLoadingPatch.Postfix(first);
        BootLoadingPatch.Restore();
        Assert.Equal(ThreadPriority.Low, Application.backgroundLoadingPriority);
        var next = new AsyncOperation();
        BootLoadingPatch.Postfix(next);
        first.Complete();
        Assert.Equal(ThreadPriority.High, Application.backgroundLoadingPriority);
        next.Complete();
        Assert.Equal(ThreadPriority.Low, Application.backgroundLoadingPriority);
    }

    private static int WarmingCount => ((ICollection)typeof(ParticlePoolRuntime)
        .GetField("Warming", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Count;

    private static void Complete(GeneralParticles owner)
    {
        for (int frame = 0; owner.Populating && frame < 100; frame++)
        { Time.frameCount++; ParticlePoolRuntime.Tick(); }
        Assert.False(owner.Populating);
    }

    [Fact]
    public void CompletedPoolsLeaveWarmupAndResumeWithoutLosingFreeQueue()
    {
        var first = new GeneralParticles { poolSize = 3 };
        var second = new GeneralParticles { poolSize = 2 };
        first.Begin(); second.Begin();
        ParticlePoolRuntime.AwakePostfix(first); ParticlePoolRuntime.AwakePostfix(second);
        Assert.Equal(2, WarmingCount);
        Complete(first); Complete(second);
        Assert.Equal(0, WarmingCount);
        Assert.Equal(3, ParticlePoolRuntime.Count(first));
        Assert.Equal(2, ParticlePoolRuntime.Count(second));
        Time.frameCount++;
        Assert.True(ParticlePoolRuntime.BeforeUpdate(first));
        Assert.Equal(0, WarmingCount);

        ParticlePoolRuntime.RestoreQueue(first);
        first.Suspend(); first.Free.Clear(); first.Begin();
        ParticlePoolRuntime.RefreshWarmup(first);
        Assert.Equal(1, WarmingCount);
        Assert.False(ParticlePoolRuntime.BeforeUpdate(first));
        Complete(first);
        Assert.Equal(0, WarmingCount);
        ParticlePoolRuntime.DestroyPrefix(first);
        Assert.Equal(new[] { 0, 1, 2 }, first.Free);
        Assert.Equal(2, ParticlePoolRuntime.Count(second));
    }

    [Fact]
    public void SuspensionOptionsAndDestructionRemoveOnlyRelevantWarmup()
    {
        var owner = new GeneralParticles { poolSize = 50 };
        owner.Begin(); ParticlePoolRuntime.AwakePostfix(owner);
        ParticlePoolRuntime.Add(owner, 7);
        ParticlePoolRuntime.RestoreQueue(owner); owner.Suspend();
        ParticlePoolRuntime.RefreshWarmup(owner);
        Assert.Equal(0, WarmingCount);

        owner.Begin(); ParticlePoolRuntime.RefreshWarmup(owner);
        Assert.Equal(1, WarmingCount);
        PerformanceRuntime.Options.EnableParticlePoolOptimization = false;
        ParticlePoolRuntime.OnOptionsChanged();
        Assert.Equal(0, WarmingCount);
        Assert.Equal(new[] { 7 }, owner.Free);
        Assert.True(ParticlePoolRuntime.BeforeUpdate(owner));
        PerformanceRuntime.Options.EnableParticlePoolOptimization = true;
        ParticlePoolRuntime.OnOptionsChanged();
        Assert.Equal(1, WarmingCount);
        ParticlePoolRuntime.DestroyPrefix(owner);
        Assert.Equal(0, WarmingCount);
        ParticlePoolRuntime.Tick();
    }

    [Fact]
    public void FailedWarmupRestoresQueueAndHandsUpdateBackToVanilla()
    {
        var owner = new GeneralParticles { poolSize = 50 };
        owner.Begin(); ParticlePoolRuntime.AwakePostfix(owner); ParticlePoolRuntime.Add(owner, 9);
        UnityEngine.Object.BeforeInstantiate = () => throw new InvalidOperationException("test failure");
        for (int frame = 0; WarmingCount != 0 && frame < 100; frame++)
        { Time.frameCount++; ParticlePoolRuntime.Tick(); }
        Assert.Equal(0, WarmingCount);
        Assert.Equal(new[] { 9 }, owner.Free);
        Assert.True(ParticlePoolRuntime.BeforeUpdate(owner));
        UnityEngine.Object.BeforeInstantiate = null;
        ParticlePoolRuntime.AwakePostfix(owner);
        Assert.Equal(1, WarmingCount);
    }

    [Fact]
    public void InactiveOrDisabledRemotePoolWaitsAndResumesWarmup()
    {
        var owner = new GeneralParticles { poolSize = 3, particleType = GeneralParticles.ParticleType.OnlineGhost };
        owner.Begin(); ParticlePoolRuntime.AwakePostfix(owner);
        owner.isActiveAndEnabled = false;
        Time.frameCount++; ParticlePoolRuntime.Tick();
        Assert.Empty(owner.particlesPool);
        owner.isActiveAndEnabled = true;
        PlayerManager.Instance = new PlayerManager();
        PlayerManager.Instance.instellingen.Settings.disable_otherplayer_particles = true;
        Time.frameCount++; ParticlePoolRuntime.Tick();
        Assert.Empty(owner.particlesPool);
        PlayerManager.Instance.instellingen.Settings.disable_otherplayer_particles = false;
        Complete(owner);
        Assert.Equal(3, owner.particlesPool.Count);
        Assert.Equal(0, WarmingCount);
    }

    [Fact]
    public void CachedMaterialRetirementRestoresPreviousSourceAndPreservesExternalSlots()
    {
        var particle = new ParticleBase();
        var owner = new MaterialLifetimeOwner { Particle = particle };
        var firstSource = new Material();
        Material first = owner.Acquire(firstSource);
        particle.rend.sharedMaterial = first; particle.trail.sharedMaterial = first;
        var external = new Material();
        var renderer = new MeshRenderer { sharedMaterial = external }; particle.rends.Add(renderer);
        var nextSource = new Material();
        Material next = owner.Acquire(nextSource);
        Assert.True(first.Destroyed);
        Assert.Same(firstSource, particle.rend.sharedMaterial);
        Assert.Same(firstSource, particle.trail.sharedMaterial);
        Assert.Same(external, renderer.sharedMaterial);
        particle.rend.sharedMaterial = next;
        owner.RestoreParticle(); owner.RestoreParticle();
        Assert.True(next.Destroyed);
        Assert.Same(nextSource, particle.rend.sharedMaterial);
        Assert.Same(external, renderer.sharedMaterial);
    }

    [Fact]
    public void RepeatedMaterialAccessDoesNotAllocateOrAssignRendererAgain()
    {
        var particle = new ParticleBase();
        Material material = MaterialLifetimePatches.ParticleMaterial(particle.rend, particle);
        for (int index = 0; index < 10; index++) MaterialLifetimePatches.ParticleMaterial(particle.rend, particle);
        int assignments = particle.rend.Assignments;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++) MaterialLifetimePatches.ParticleMaterial(particle.rend, particle);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(assignments, particle.rend.Assignments);
        Assert.Same(material, particle.rend.sharedMaterial);
    }

    [Fact]
    public void CheckpointReplacementRestoresOldSourceBeforeCallerAssignsNewClone()
    {
        var checkpoint = new CheckpointGlowController();
        var owner = new MaterialLifetimeOwner { Checkpoint = checkpoint };
        var firstSource = new Material();
        Material first = owner.Acquire(firstSource);
        checkpoint.SetMaterials(first); checkpoint.rend.sharedMaterial = first;
        var nextSource = new Material();
        Material next = owner.Acquire(nextSource);
        Assert.True(first.Destroyed);
        Assert.Same(firstSource, checkpoint.Base);
        Assert.Same(firstSource, checkpoint.Altered);
        Assert.Same(firstSource, checkpoint.rend.sharedMaterial);
        checkpoint.SetMaterials(next); checkpoint.rend.sharedMaterial = next;
        owner.RestoreParticle();
        Assert.True(next.Destroyed);
        Assert.Same(nextSource, checkpoint.Base);
        Assert.Same(nextSource, checkpoint.Altered);
        Assert.Same(nextSource, checkpoint.rend.sharedMaterial);
    }
}
