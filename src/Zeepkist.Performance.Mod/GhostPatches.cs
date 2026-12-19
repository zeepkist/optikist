using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ZeepCentraal.Optikist;

internal static class GhostRuntime
{
    private sealed class FadeState
    {
        public Material? Material;
        public readonly List<Material[]> FadedMaterials = new List<Material[]>();
        public readonly List<Material> ScratchMaterials = new List<Material>();
        public readonly Dictionary<int, Material[]> RestoreBuffers = new Dictionary<int, Material[]>();
        public bool AllShadowsOn = true;
        public bool? Faded;
        public bool? Hidden;
        public Color LastColor;
        public bool HasColor;
    }

    private sealed class ParticleState
    {
        public int OriginalPoolSize;
        public bool Suspended;
    }

    private sealed class EmitterState
    {
        public bool Started;
        public bool DisabledByPlugin;
    }

    private sealed class RigidbodyState
    {
        public Rigidbody Body = null!;
        public bool Kinematic;
        public bool DetectCollisions;
    }

    private sealed class RagdollState
    {
        public readonly List<RigidbodyState> Bodies = new List<RigidbodyState>();
        public bool Suspended;
    }

    internal sealed class WheelState
    {
        public int Phase;
        public bool Initialized;
        public Vector3 LastRaycastPosition;
        public RaycastHit Hit;
        public bool Grounded;
        public bool HasRaycast;
        public bool LastPhysicsDisabled;
    }

    private static readonly ConditionalWeakTable<FadeGhostModel, FadeState> FadeStates =
        new ConditionalWeakTable<FadeGhostModel, FadeState>();
    private static readonly ConditionalWeakTable<GeneralParticles, ParticleState> ParticleStates =
        new ConditionalWeakTable<GeneralParticles, ParticleState>();
    private static readonly ConditionalWeakTable<UnityParticleCustomEmitter, EmitterState> EmitterStates =
        new ConditionalWeakTable<UnityParticleCustomEmitter, EmitterState>();
    private static readonly ConditionalWeakTable<FakeRagdollManagerOnline, RagdollState> RagdollStates =
        new ConditionalWeakTable<FakeRagdollManagerOnline, RagdollState>();
    private static readonly ConditionalWeakTable<Ghost_AnimateWheel_v16, WheelState> WheelStates =
        new ConditionalWeakTable<Ghost_AnimateWheel_v16, WheelState>();

    private static readonly HashSet<GeneralParticles> Particles = new HashSet<GeneralParticles>();
    private static readonly HashSet<FadeGhostModel> Fades = new HashSet<FadeGhostModel>();
    private static readonly HashSet<UnityParticlesBridge> Bridges = new HashSet<UnityParticlesBridge>();
    private static readonly HashSet<UnityParticleCustomEmitter> Emitters = new HashSet<UnityParticleCustomEmitter>();
    private static readonly HashSet<FakeRagdollManagerOnline> Ragdolls = new HashSet<FakeRagdollManagerOnline>();

    private static AccessTools.FieldRef<GeneralParticles, bool> ParticlePopulating = null!;
    private static AccessTools.FieldRef<GeneralParticles, int> ParticleCurrentIndex = null!;
    private static AccessTools.FieldRef<GeneralParticles, GameObject?> ParticleHolder = null!;
    private static AccessTools.FieldRef<GeneralParticles, List<int>> ParticleFreeList = null!;
    private static AccessTools.FieldRef<GeneralParticles, Vector3> ParticlePreviousPosition = null!;

    internal static void PrepareParticles()
    {
        ParticlePopulating = AccessTools.FieldRefAccess<GeneralParticles, bool>("isPopulatingPool");
        ParticleCurrentIndex = AccessTools.FieldRefAccess<GeneralParticles, int>("populatingPoolCurrentI");
        ParticleHolder = AccessTools.FieldRefAccess<GeneralParticles, GameObject?>("particleGameObject");
        ParticleFreeList = AccessTools.FieldRefAccess<GeneralParticles, List<int>>("freeParticles");
        ParticlePreviousPosition = AccessTools.FieldRefAccess<GeneralParticles, Vector3>("previousPosition");
    }

    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, RaycastHit> WheelHit = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, bool> WheelGrounded = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, float> WheelPosX = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, float> WheelPosZ = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, float> WheelOriginalDistance = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, Vector3> WheelRotation = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, float> WheelRps = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, PhysicsScene> WheelPhysicsScene = null!;
    private static AccessTools.FieldRef<Ghost_AnimateWheel_v16, byte> WheelPreviousPowerup = null!;

    internal static void PrepareWheels()
    {
        WheelHit = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, RaycastHit>("hit");
        WheelGrounded = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, bool>("isGrounded");
        WheelPosX = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, float>("posX");
        WheelPosZ = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, float>("posZ");
        WheelOriginalDistance = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, float>("originalPositionDistance");
        WheelRotation = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, Vector3>("rotation");
        WheelRps = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, float>("rps");
        WheelPhysicsScene = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, PhysicsScene>("physicsScene");
        WheelPreviousPowerup = AccessTools.FieldRefAccess<Ghost_AnimateWheel_v16, byte>("previousPowerup");
    }

    private static int _nextWheelPhase;

    public static void BeforeGhostModelSetup(NetworkedZeepkistGhost ghost)
    {
        if (ghost.ghostFader != null && FadeStates.TryGetValue(ghost.ghostFader, out FadeState state))
        {
            RestoreFadeRenderers(ghost.ghostFader, state);
            state.Faded = null;
            state.Hidden = null;
        }
    }

    public static void BeforeFadeSetup(FadeGhostModel fade)
    {
        if (!FadeStates.TryGetValue(fade, out FadeState state))
            return;

        RestoreFadeRenderers(fade, state);
        // Cosmetics have already been applied. Never restore unowned slots here.
        DestroyMaterial(state.Material);
        FadeMaterialOwner owner = fade.GetComponent<FadeMaterialOwner>();
        if (owner != null)
            owner.ClearOwner();
        state.Material = null;
        state.FadedMaterials.Clear();
        state.RestoreBuffers.Clear();
    }

    public static void AfterFadeSetup(FadeGhostModel fade, Material material)
    {
        FadeState state = FadeStates.GetOrCreateValue(fade);
        state.Material = material;
        state.AllShadowsOn = true;
        state.Faded = null;
        state.Hidden = null;
        state.HasColor = false;
        RebuildFadeArrays(fade, state);

        FadeMaterialOwner owner = fade.gameObject.GetComponent<FadeMaterialOwner>();
        if (owner == null)
            owner = fade.gameObject.AddComponent<FadeMaterialOwner>();
        owner.SetOwner(fade, material);
        Fades.Add(fade);
    }

    public static bool UpdateFade(FadeGhostModel fade)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableFadeMaterialCaching)
            return true;
        if (!FadeStates.TryGetValue(fade, out FadeState state) || state.Material == null)
            return true;
        if (PlayerManager.Instance == null ||
            PlayerManager.Instance.currentMaster == null ||
            PlayerManager.Instance.currentMaster.carSetups.Count == 0 ||
            fade.fadeTheseTransforms.Count == 0)
        {
            return false;
        }

        if (state.FadedMaterials.Count != fade.modelMaterials.Count)
        {
            RebuildFadeArrays(fade, state);
            state.Faded = null;
        }

        PlayerManager manager = PlayerManager.Instance;
        float playerDistance = Vector3.Distance(
            fade.fadeTheseTransforms[0].position,
            manager.currentMaster.carSetups[0].transform.position);
        float scaledDistance = manager.currentMaster.isPhotoMode ? 1000f : playerDistance;
        float fadeAmount = Mathf.Lerp(0.1f, 0.5f, Mathf.InverseLerp(3f, 8f, scaledDistance));

        bool shadowsOn = !manager.instellingen.Settings.disable_online_player_shadows &&
                         playerDistance <= manager.instellingen.Settings.shadow_off_distance;
        if (state.AllShadowsOn != shadowsOn)
        {
            state.AllShadowsOn = shadowsOn;
            foreach (Renderer renderer in fade.modelRenderers)
            {
                if (renderer != null)
                    renderer.shadowCastingMode = shadowsOn
                        ? UnityEngine.Rendering.ShadowCastingMode.On
                        : UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        if (manager.instellingen.Settings.online_disable_fade_players)
        {
            SetFadeMode(fade, state, false);
            SetHidden(fade, state, fadeAmount < 0.3f);
            RemoveDestroyedFadeRenderers(fade, state);
            return false;
        }

        SetHidden(fade, state, false);
        Color color = new Color(
            fade.ghost.player.chatColor.r,
            fade.ghost.player.chatColor.g,
            fade.ghost.player.chatColor.b,
            fadeAmount);
        if (!state.HasColor || state.LastColor != color)
        {
            state.Material.color = color;
            state.LastColor = color;
            state.HasColor = true;
        }

        SetFadeMode(fade, state, fadeAmount < 0.499f);
        RemoveDestroyedFadeRenderers(fade, state);
        return false;
    }

    public static void CaptureParticleDefaults(GeneralParticles particles)
    {
        ParticleState state = ParticleStates.GetOrCreateValue(particles);
        state.OriginalPoolSize = particles.poolSize;
        Particles.Add(particles);
    }

    public static bool BeforeParticleUpdate(GeneralParticles particles)
    {
        if (particles.particleType != GeneralParticles.ParticleType.OnlineGhost)
            return true;

        ParticleState state = ParticleStates.GetOrCreateValue(particles);
        Particles.Add(particles);
        bool shouldSuspend = PerformanceRuntime.Active &&
                             PerformanceRuntime.Options.EnableDisabledParticleSuspension &&
                             PlayerManager.Instance != null &&
                             (!PlayerManager.Instance.instellingen.Settings.particles ||
                              PlayerManager.Instance.instellingen.Settings.disable_otherplayer_particles);

        if (shouldSuspend)
        {
            if (!state.Suspended)
                SuspendParticles(particles, state);
            return false;
        }

        if (state.Suspended)
            ResumeParticles(particles, state);
        return true;
    }

    public static void RegisterBridge(UnityParticlesBridge bridge)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableDisabledParticleSuspension)
            return;
        Bridges.Add(bridge);
        bridge.enabled = false;
    }

    public static void EmitterStarting(UnityParticleCustomEmitter emitter)
    {
        EmitterState state = EmitterStates.GetOrCreateValue(emitter);
        state.Started = true;
        Emitters.Add(emitter);
        UpdateEmitterEnabled(emitter, state);
    }

    public static void BeforeSetEmitting(UnityParticleCustomEmitter emitter, bool active)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableDisabledParticleSuspension)
            return;
        EmitterState state = EmitterStates.GetOrCreateValue(emitter);
        Emitters.Add(emitter);
        if (active && state.DisabledByPlugin)
        {
            emitter.enabled = true;
            state.DisabledByPlugin = false;
        }
    }

    public static void AfterSetEmitting(UnityParticleCustomEmitter emitter)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableDisabledParticleSuspension)
            return;
        UpdateEmitterEnabled(emitter, EmitterStates.GetOrCreateValue(emitter));
    }

    public static void UpdateRagdoll(FakeRagdollManagerOnline ragdoll)
    {
        RagdollState state = RagdollStates.GetOrCreateValue(ragdoll);
        Ragdolls.Add(ragdoll);
        if (state.Bodies.Count == 0)
            CaptureRagdollBodies(ragdoll, state);

        bool shouldSuspend = PerformanceRuntime.Active &&
                             PerformanceRuntime.Options.EnableDisabledRagdollSuspension &&
                             PlayerManager.Instance != null &&
                             PlayerManager.Instance.instellingen.Settings.online_disable_physics;
        if (shouldSuspend && !state.Suspended)
            SuspendRagdoll(state);
        else if (!shouldSuspend && state.Suspended)
            RestoreRagdoll(ragdoll, state, true);
    }

    public static bool UpdateWheel(Ghost_AnimateWheel_v16 wheel)
    {
        if (!PerformanceRuntime.Active || (!PerformanceRuntime.Options.EnableDistantWheelPhysicsLod && !RemoteWheelJobs.Enabled))
            return true;
        if (PlayerManager.Instance == null || wheel.daGhost == null)
            return true;

        byte previousPowerup = WheelPreviousPowerup(wheel);
        bool powerupChanged = previousPowerup != wheel.daGhost.zeepkistPowerUp;
        if (powerupChanged)
        {
            wheel.wheelPosition.SetWheelState(wheel.daGhost.zeepkistPowerUp);
            WheelPreviousPowerup(wheel) = wheel.daGhost.zeepkistPowerUp;
        }

        float maximumDistance = wheel.suspensionLength + wheel.wheelRadius;
        float radius = wheel.wheelRadius;
        float originalDistance = wheel.normalOriginalDistance;
        wheel.axle.wheel = wheel.wheelModel;
        if (wheel.daGhost.zeepkistPowerUp == 2)
        {
            maximumDistance = wheel.suspensionLength_offroad + wheel.wheelRadius_offroad;
            radius = wheel.wheelRadius_offroad;
            originalDistance = wheel.offroadOriginalDistance;
            wheel.axle.wheel = wheel.offroadWheelModel;
        }
        WheelOriginalDistance(wheel) = originalDistance;

        WheelState state = WheelStates.GetOrCreateValue(wheel);
        if (!state.Initialized)
        {
            state.Initialized = true;
            state.Phase = _nextWheelPhase++;
            state.LastRaycastPosition = wheel.transform.position;
        }

        bool distantLod = PerformanceRuntime.Options.EnableDistantWheelPhysicsLod;
        bool nearby = distantLod && DistanceToViewOrPlayer(wheel.transform.position) < PerformanceRuntime.Options.WheelPhysicsLodStartDistance;
        bool teleported = distantLod && Vector3.SqrMagnitude(wheel.transform.position - state.LastRaycastPosition) > 25f;
        bool physicsDisabled = PlayerManager.Instance.instellingen.Settings.online_disable_physics;
        bool physicsSettingChanged = state.HasRaycast && state.LastPhysicsDisabled != physicsDisabled;
        state.LastPhysicsDisabled = physicsDisabled;
        bool scheduled = FrameSchedulers.ShouldRunPhase(
            Time.frameCount,
            state.Phase,
            PerformanceRuntime.Options.DistantWheelRaycastInterval,
            !distantLod || nearby || teleported || powerupChanged || physicsSettingChanged || !state.HasRaycast);

        if (!physicsDisabled && scheduled)
        {
            PhysicsScene physicsScene = WheelPhysicsScene(wheel);
            if (RemoteWheelJobs.Enabled)
            {
                RemoteWheelJobs.Enqueue(wheel, state, physicsScene, maximumDistance, radius, originalDistance);
                return false;
            }
            state.Grounded = physicsScene.Raycast(
                wheel.transform.position,
                -wheel.daGhost.ghostModel.transform.up,
                out state.Hit,
                maximumDistance,
                wheel.raymask);
            state.LastRaycastPosition = wheel.transform.position;
            state.HasRaycast = true;
            WheelHit(wheel) = state.Hit;
            WheelGrounded(wheel) = state.Grounded;
        }
        else if (physicsDisabled)
        {
            state.Grounded = false;
            WheelGrounded(wheel) = false;
        }

        ApplyWheelVisuals(wheel, state, radius, originalDistance);
        return false;
    }

    internal static void CommitWheelHit(Ghost_AnimateWheel_v16 wheel, WheelState state, RaycastHit hit, bool grounded, Vector3 origin)
    {
        state.Hit = hit; state.Grounded = grounded; state.HasRaycast = true; state.LastRaycastPosition = origin;
        WheelHit(wheel) = hit; WheelGrounded(wheel) = grounded;
    }

    internal static void ResetWheel(Ghost_AnimateWheel_v16 wheel) => WheelStates.Remove(wheel);

    internal static void ApplyWheelVisuals(Ghost_AnimateWheel_v16 wheel, WheelState state, float radius, float originalDistance)
    {
        float posX = WheelPosX(wheel);
        float posZ = WheelPosZ(wheel);
        if (state.Grounded)
        {
            wheel.wheelModel.transform.position = state.Hit.point + wheel.daGhost.ghostModel.transform.up * wheel.wheelRadius;
            float localY = -state.Hit.distance + radius;
            wheel.transform.localPosition = Vector3.Lerp(
                wheel.transform.localPosition,
                new Vector3(posX, localY, posZ),
                30f * Time.deltaTime);
        }
        else
        {
            wheel.transform.localPosition = Vector3.Lerp(
                wheel.transform.localPosition,
                new Vector3(posX, originalDistance, posZ),
                15f * Time.deltaTime);
        }

        float rps = wheel.daGhost.GetVelocity() / 3.6f / radius * 57.2958f;
        if (wheel.daGhost.brake && wheel.isBrakeWheel)
            rps = 0f;
        Vector3 rotation = wheel.rotationAxis * rps;
        if (float.IsInfinity(rotation.z) || float.IsNaN(rotation.z))
            rotation = Vector3.zero;
        WheelRps(wheel) = rps;
        WheelRotation(wheel) = rotation;

        if (wheel.daGhost.zeepkistPowerUp == 2)
            wheel.offroadWheelModel.Rotate(rotation * Time.deltaTime);
        else if (wheel.daGhost.zeepkistPowerUp != 1)
            wheel.wheelModel.Rotate(rotation * Time.deltaTime);
    }

    public static void OnOptionsChanged()
    {
        if (!PerformanceRuntime.Active)
        {
            RestoreAll(true);
            return;
        }
        if (!PerformanceRuntime.Options.EnableFadeMaterialCaching)
            RestoreFades(false);
        if (!PerformanceRuntime.Options.EnableDisabledParticleSuspension)
            RestoreParticlesAndEmitters();
        else
        {
            foreach (UnityParticlesBridge bridge in Bridges)
            {
                if (bridge != null)
                    bridge.enabled = false;
            }
            foreach (UnityParticleCustomEmitter emitter in Emitters)
            {
                if (emitter != null && EmitterStates.TryGetValue(emitter, out EmitterState state))
                    UpdateEmitterEnabled(emitter, state);
            }
        }
        if (!PerformanceRuntime.Options.EnableDisabledRagdollSuspension)
            RestoreRagdolls();
    }

    public static void PruneDestroyed()
    {
        Particles.RemoveWhere(value => value == null);
        Fades.RemoveWhere(value => value == null);
        Bridges.RemoveWhere(value => value == null);
        Emitters.RemoveWhere(value => value == null);
        Ragdolls.RemoveWhere(value => value == null);
    }

    public static void Shutdown() => RestoreAll(true);

    public static void DestroyFadeMaterial(FadeGhostModel fade, Material material)
    {
        if (fade != null && FadeStates.TryGetValue(fade, out FadeState state))
            RestoreFadeRenderers(fade, state);
        DestroyMaterial(material);
    }

    private static void RebuildFadeArrays(FadeGhostModel fade, FadeState state)
    {
        state.FadedMaterials.Clear();
        for (int index = 0; index < fade.modelMaterials.Count; index++)
        {
            var materials = new Material[fade.modelMaterials[index].Length];
            if (!state.RestoreBuffers.ContainsKey(materials.Length))
                state.RestoreBuffers.Add(materials.Length, new Material[materials.Length]);
            if (state.ScratchMaterials.Capacity < materials.Length)
                state.ScratchMaterials.Capacity = materials.Length;
            for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
                materials[materialIndex] = state.Material!;
            state.FadedMaterials.Add(materials);
        }
    }

    private static void SetFadeMode(FadeGhostModel fade, FadeState state, bool faded)
    {
        if (state.Faded == faded)
            return;
        state.Faded = faded;
        int count = Math.Min(fade.modelRenderers.Count, fade.modelMaterials.Count);
        count = Math.Min(count, state.FadedMaterials.Count);
        for (int index = 0; index < count; index++)
        {
            Renderer renderer = fade.modelRenderers[index];
            if (renderer != null)
            {
                if (faded)
                    renderer.sharedMaterials = state.FadedMaterials[index];
                else
                    RestoreOwnedMaterials(renderer, fade.modelMaterials[index], state);
            }
        }
    }

    private static void SetHidden(FadeGhostModel fade, FadeState state, bool hidden)
    {
        if (state.Hidden == hidden)
            return;
        state.Hidden = hidden;
        foreach (Renderer renderer in fade.modelRenderers)
        {
            if (renderer != null)
                renderer.enabled = !hidden;
        }
    }

    private static void RemoveDestroyedFadeRenderers(FadeGhostModel fade, FadeState state)
    {
        for (int index = fade.modelRenderers.Count - 1; index >= 0; index--)
        {
            if (fade.modelRenderers[index] != null)
                continue;
            fade.modelRenderers.RemoveAt(index);
            if (index < fade.modelMaterials.Count)
                fade.modelMaterials.RemoveAt(index);
            if (index < state.FadedMaterials.Count)
                state.FadedMaterials.RemoveAt(index);
        }
    }

    private static void RestoreFadeRenderers(FadeGhostModel fade, FadeState state)
    {
        int count = Math.Min(fade.modelRenderers.Count, fade.modelMaterials.Count);
        for (int index = 0; index < count; index++)
        {
            Renderer renderer = fade.modelRenderers[index];
            if (renderer != null)
            {
                RestoreOwnedMaterials(renderer, fade.modelMaterials[index], state);
                if (state.Hidden == true)
                    renderer.enabled = true;
            }
        }
    }

    private static void RestoreOwnedMaterials(Renderer renderer, Material[] original, FadeState state)
    {
        if (state.Material == null)
            return;
        renderer.GetSharedMaterials(state.ScratchMaterials);
        if (FadeMaterialOwnership.Restore(state.ScratchMaterials, original, state.Material))
        {
            int count = state.ScratchMaterials.Count;
            if (!state.RestoreBuffers.TryGetValue(count, out Material[] buffer))
            {
                // Material-slot membership changed outside the normal setup path.
                buffer = new Material[count];
                state.RestoreBuffers.Add(count, buffer);
            }
            state.ScratchMaterials.CopyTo(buffer);
            renderer.sharedMaterials = buffer;
            Array.Clear(buffer, 0, buffer.Length);
        }
        state.ScratchMaterials.Clear();
    }

    private static void SuspendParticles(GeneralParticles particles, ParticleState state)
    {
        ParticlePoolRuntime.RestoreQueue(particles);
        foreach (ParticleBase particle in particles.particlesPool)
        {
            if (particle != null)
                Object.Destroy(particle.gameObject);
        }
        particles.particlesPool.Clear();
        ParticleFreeList(particles).Clear();
        GameObject? holder = ParticleHolder(particles);
        if (holder != null)
            Object.Destroy(holder);
        ParticleHolder(particles) = null;
        ParticlePopulating(particles) = false;
        ParticleCurrentIndex(particles) = 0;
        ParticlePoolRuntime.RefreshWarmup(particles);
        state.Suspended = true;
    }

    private static void ResumeParticles(GeneralParticles particles, ParticleState state)
    {
        state.Suspended = false;
        if (PlayerManager.Instance == null || !PlayerManager.Instance.instellingen.Settings.particles)
            return;
        particles.poolSize = Mathf.RoundToInt(state.OriginalPoolSize * PlayerManager.Instance.instellingen.Settings.particle_multiplier);
        var holder = new GameObject(particles.name);
        holder.transform.SetParent(null);
        ParticleHolder(particles) = holder;
        ParticleCurrentIndex(particles) = 0;
        ParticlePopulating(particles) = true;
        ParticlePreviousPosition(particles) = particles.transform.position;
        ParticlePoolRuntime.RefreshWarmup(particles);
    }

    private static void UpdateEmitterEnabled(UnityParticleCustomEmitter emitter, EmitterState state)
    {
        if (!state.Started || emitter.isEmitting)
            return;
        emitter.enabled = false;
        state.DisabledByPlugin = true;
    }

    private static void CaptureRagdollBodies(FakeRagdollManagerOnline ragdoll, RagdollState state)
    {
        AddRigidbody(state, ragdoll.baseRigidbody);
        AddRigidbody(state, ragdoll.baseLeftArm);
        AddRigidbody(state, ragdoll.baseRightArm);
        AddRigidbody(state, ragdoll.baseLeftLeg);
        AddRigidbody(state, ragdoll.baseRightLeg);
        AddRigidbody(state, ragdoll.baseBottom);
    }

    private static void AddRigidbody(RagdollState state, Rigidbody body)
    {
        if (body == null)
            return;
        state.Bodies.Add(new RigidbodyState
        {
            Body = body,
            Kinematic = body.isKinematic,
            DetectCollisions = body.detectCollisions,
        });
    }

    private static void SuspendRagdoll(RagdollState state)
    {
        foreach (RigidbodyState value in state.Bodies)
        {
            if (value.Body == null)
                continue;
            value.Body.velocity = Vector3.zero;
            value.Body.angularVelocity = Vector3.zero;
            value.Body.isKinematic = true;
            value.Body.detectCollisions = false;
        }
        state.Suspended = true;
    }

    private static void RestoreRagdoll(FakeRagdollManagerOnline ragdoll, RagdollState state, bool resynchronize)
    {
        foreach (RigidbodyState value in state.Bodies)
        {
            if (value.Body == null)
                continue;
            value.Body.isKinematic = value.Kinematic;
            value.Body.detectCollisions = value.DetectCollisions;
        }
        state.Suspended = false;
        if (resynchronize && ragdoll != null && PlayerManager.Instance != null)
        {
            ragdoll.ResetRagdollPose();
            ragdoll.WarpInstantly();
        }
    }

    private static void RestoreAll(bool destroyFadeMaterials)
    {
        RestoreFades(destroyFadeMaterials);
        RestoreParticlesAndEmitters();
        RestoreRagdolls();
    }

    private static void RestoreFades(bool destroyMaterials)
    {
        foreach (FadeGhostModel fade in Fades)
        {
            if (fade == null || !FadeStates.TryGetValue(fade, out FadeState fadeState))
                continue;
            RestoreFadeRenderers(fade, fadeState);
            fadeState.Faded = false;
            fadeState.Hidden = false;
            if (destroyMaterials)
            {
                DestroyMaterial(fadeState.Material);
                fadeState.Material = null;
                FadeMaterialOwner owner = fade.GetComponent<FadeMaterialOwner>();
                if (owner != null)
                    owner.ClearOwner();
            }
        }
    }

    private static void RestoreParticlesAndEmitters()
    {
        foreach (GeneralParticles particles in Particles)
        {
            if (particles != null && ParticleStates.TryGetValue(particles, out ParticleState particleState) && particleState.Suspended)
                ResumeParticles(particles, particleState);
        }
        foreach (UnityParticlesBridge bridge in Bridges)
        {
            if (bridge != null)
                bridge.enabled = true;
        }
        foreach (UnityParticleCustomEmitter emitter in Emitters)
        {
            if (emitter != null && EmitterStates.TryGetValue(emitter, out EmitterState emitterState) && emitterState.DisabledByPlugin)
            {
                emitter.enabled = true;
                emitterState.DisabledByPlugin = false;
            }
        }
    }

    private static void RestoreRagdolls()
    {
        foreach (FakeRagdollManagerOnline ragdoll in Ragdolls)
        {
            if (ragdoll != null && RagdollStates.TryGetValue(ragdoll, out RagdollState ragdollState) && ragdollState.Suspended)
                RestoreRagdoll(ragdoll, ragdollState, false);
        }
    }

    private static float DistanceToViewOrPlayer(Vector3 position)
    {
        Camera camera = Camera.main;
        if (camera != null)
            return Vector3.Distance(position, camera.transform.position);

        GameMaster master = PlayerManager.Instance.currentMaster;
        if (master == null)
            return 0f;
        float distance = float.PositiveInfinity;
        foreach (SetupCar car in master.carSetups)
            distance = Mathf.Min(distance, Vector3.Distance(position, car.transform.position));
        return distance;
    }

    private static void DestroyMaterial(Material? material)
    {
        if (material != null)
            Object.Destroy(material);
    }

}

public sealed class FadeMaterialOwner : MonoBehaviour
{
    private FadeGhostModel? _fade;
    private Material? _material;

    public void SetOwner(FadeGhostModel fade, Material material)
    {
        _fade = fade;
        _material = material;
    }

    public void ClearOwner()
    {
        _fade = null;
        _material = null;
    }

    private void OnDestroy()
    {
        if (_material != null)
            GhostRuntime.DestroyFadeMaterial(_fade!, _material);
        _material = null;
        _fade = null;
    }
}

internal static class GhostPatches
{
    public static void GhostModelSetupPrefix(NetworkedZeepkistGhost __instance)
        => GhostRuntime.BeforeGhostModelSetup(__instance);

    public static void FadeSetupPrefix(FadeGhostModel __instance)
        => GhostRuntime.BeforeFadeSetup(__instance);

    public static void FadeSetupPostfix(FadeGhostModel __instance, Material ___localMaterial)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableFadeMaterialCaching)
            GhostRuntime.AfterFadeSetup(__instance, ___localMaterial);
    }

    public static bool FadeUpdatePrefix(FadeGhostModel __instance) => GhostRuntime.UpdateFade(__instance);

    public static void ParticleAwakePrefix(GeneralParticles __instance) => GhostRuntime.CaptureParticleDefaults(__instance);
    public static bool ParticleUpdatePrefix(GeneralParticles __instance)
        => (!FeatureAvailability.Available(Feature.Particles) || GhostRuntime.BeforeParticleUpdate(__instance))
            && ParticlePoolRuntime.BeforeUpdate(__instance);
    public static void BridgeStartPostfix(UnityParticlesBridge __instance) => GhostRuntime.RegisterBridge(__instance);
    public static void EmitterStartPostfix(UnityParticleCustomEmitter __instance) => GhostRuntime.EmitterStarting(__instance);
    public static void EmitterSetPrefix(UnityParticleCustomEmitter __instance, bool active) => GhostRuntime.BeforeSetEmitting(__instance, active);
    public static void EmitterSetPostfix(UnityParticleCustomEmitter __instance) => GhostRuntime.AfterSetEmitting(__instance);
    public static void RagdollSetupPostfix(FakeRagdollManagerOnline __instance) => GhostRuntime.UpdateRagdoll(__instance);
    public static void RagdollUpdatePrefix(FakeRagdollManagerOnline __instance) => GhostRuntime.UpdateRagdoll(__instance);
    public static bool WheelUpdatePrefix(Ghost_AnimateWheel_v16 __instance) => GhostRuntime.UpdateWheel(__instance);
}
