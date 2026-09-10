using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ZeepCentraal.Optikist;

internal static class GhostRuntime
{
    private sealed class InterpolationState
    {
        public readonly BoundedObjectPool<NetworkedZeepkistGhost.TrackedPosition> Pool =
            new BoundedObjectPool<NetworkedZeepkistGhost.TrackedPosition>(
                () => new NetworkedZeepkistGhost.TrackedPosition(),
                64);
        public readonly List<NetworkedZeepkistGhost.TrackedPosition> BeforeUpdate =
            new List<NetworkedZeepkistGhost.TrackedPosition>();
        public NetworkedZeepkistGhost.TrackedPosition? PreviousBeforeUpdate;
    }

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

    private sealed class WheelState
    {
        public int Phase;
        public bool Initialized;
        public Vector3 LastRaycastPosition;
        public RaycastHit Hit;
        public bool Grounded;
        public bool HasRaycast;
        public bool LastPhysicsDisabled;
    }

    private static readonly ConditionalWeakTable<NetworkedZeepkistGhost, InterpolationState> InterpolationStates =
        new ConditionalWeakTable<NetworkedZeepkistGhost, InterpolationState>();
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

    private static readonly FieldInfo ParticlePopulatingField = RequireField(typeof(GeneralParticles), "isPopulatingPool");
    private static readonly FieldInfo ParticleCurrentIndexField = RequireField(typeof(GeneralParticles), "populatingPoolCurrentI");
    private static readonly FieldInfo ParticleHolderField = RequireField(typeof(GeneralParticles), "particleGameObject");
    private static readonly FieldInfo ParticleFreeListField = RequireField(typeof(GeneralParticles), "freeParticles");
    private static readonly FieldInfo ParticlePreviousPositionField = RequireField(typeof(GeneralParticles), "previousPosition");
    private static readonly FieldInfo WheelHitField = RequireField(typeof(Ghost_AnimateWheel_v16), "hit");
    private static readonly FieldInfo WheelGroundedField = RequireField(typeof(Ghost_AnimateWheel_v16), "isGrounded");
    private static readonly FieldInfo WheelPosXField = RequireField(typeof(Ghost_AnimateWheel_v16), "posX");
    private static readonly FieldInfo WheelPosZField = RequireField(typeof(Ghost_AnimateWheel_v16), "posZ");
    private static readonly FieldInfo WheelOriginalDistanceField = RequireField(typeof(Ghost_AnimateWheel_v16), "originalPositionDistance");
    private static readonly FieldInfo WheelRotationField = RequireField(typeof(Ghost_AnimateWheel_v16), "rotation");
    private static readonly FieldInfo WheelRpsField = RequireField(typeof(Ghost_AnimateWheel_v16), "rps");
    private static readonly FieldInfo WheelPhysicsSceneField = RequireField(typeof(Ghost_AnimateWheel_v16), "physicsScene");
    private static readonly FieldInfo WheelPreviousPowerupField = RequireField(typeof(Ghost_AnimateWheel_v16), "previousPowerup");
    private static int _nextWheelPhase;

    public static NetworkedZeepkistGhost.TrackedPosition RentTrackedPosition(NetworkedZeepkistGhost ghost)
        => InterpolationStates.GetOrCreateValue(ghost).Pool.Rent();

    public static void ReturnTrackedPosition(NetworkedZeepkistGhost ghost, NetworkedZeepkistGhost.TrackedPosition? value)
    {
        if (value == null)
            return;

        value.State = default;
        value.StatePosition = default;
        value.StateRotation = default;
        value.StateRunTime = 0f;
        value.StateVelocity = 0;
        value.StateZeepkistSteer = 0;
        value.StateInputSteer = 0;
        InterpolationStates.GetOrCreateValue(ghost).Pool.Return(value);
    }

    public static void ClearTrackedPositions(
        NetworkedZeepkistGhost ghost,
        List<NetworkedZeepkistGhost.TrackedPosition> tracked,
        NetworkedZeepkistGhost.TrackedPosition? previous)
    {
        var returned = new HashSet<NetworkedZeepkistGhost.TrackedPosition>();
        foreach (NetworkedZeepkistGhost.TrackedPosition value in tracked)
        {
            if (returned.Add(value))
                ReturnTrackedPosition(ghost, value);
        }

        if (previous != null && returned.Add(previous))
            ReturnTrackedPosition(ghost, previous);
    }

    public static void BeforeGhostUpdate(
        NetworkedZeepkistGhost ghost,
        List<NetworkedZeepkistGhost.TrackedPosition> tracked,
        NetworkedZeepkistGhost.TrackedPosition? previous)
    {
        InterpolationState state = InterpolationStates.GetOrCreateValue(ghost);
        state.BeforeUpdate.Clear();
        state.BeforeUpdate.AddRange(tracked);
        state.PreviousBeforeUpdate = previous;
    }

    public static void AfterGhostUpdate(
        NetworkedZeepkistGhost ghost,
        List<NetworkedZeepkistGhost.TrackedPosition> tracked,
        NetworkedZeepkistGhost.TrackedPosition? previous)
    {
        InterpolationState state = InterpolationStates.GetOrCreateValue(ghost);
        foreach (NetworkedZeepkistGhost.TrackedPosition value in state.BeforeUpdate)
        {
            if (!tracked.Contains(value) && !ReferenceEquals(value, previous))
                ReturnTrackedPosition(ghost, value);
        }
        NetworkedZeepkistGhost.TrackedPosition? oldPrevious = state.PreviousBeforeUpdate;
        if (oldPrevious != null &&
            !state.BeforeUpdate.Contains(oldPrevious) &&
            !tracked.Contains(oldPrevious) &&
            !ReferenceEquals(oldPrevious, previous))
        {
            ReturnTrackedPosition(ghost, oldPrevious);
        }
        state.BeforeUpdate.Clear();
        state.PreviousBeforeUpdate = null;
    }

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
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableDistantWheelPhysicsLod)
            return true;
        if (PlayerManager.Instance == null || wheel.daGhost == null)
            return true;

        var previousPowerup = (byte)WheelPreviousPowerupField.GetValue(wheel);
        bool powerupChanged = previousPowerup != wheel.daGhost.zeepkistPowerUp;
        if (powerupChanged)
        {
            wheel.wheelPosition.SetWheelState(wheel.daGhost.zeepkistPowerUp);
            WheelPreviousPowerupField.SetValue(wheel, wheel.daGhost.zeepkistPowerUp);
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
        WheelOriginalDistanceField.SetValue(wheel, originalDistance);

        WheelState state = WheelStates.GetOrCreateValue(wheel);
        if (!state.Initialized)
        {
            state.Initialized = true;
            state.Phase = _nextWheelPhase++;
            state.LastRaycastPosition = wheel.transform.position;
        }

        float distance = DistanceToViewOrPlayer(wheel.transform.position);
        bool nearby = distance < PerformanceRuntime.Options.WheelPhysicsLodStartDistance;
        bool teleported = Vector3.SqrMagnitude(wheel.transform.position - state.LastRaycastPosition) > 25f;
        bool physicsDisabled = PlayerManager.Instance.instellingen.Settings.online_disable_physics;
        bool physicsSettingChanged = state.HasRaycast && state.LastPhysicsDisabled != physicsDisabled;
        state.LastPhysicsDisabled = physicsDisabled;
        bool scheduled = FrameSchedulers.ShouldRunPhase(
            Time.frameCount,
            state.Phase,
            PerformanceRuntime.Options.DistantWheelRaycastInterval,
            nearby || teleported || powerupChanged || physicsSettingChanged || !state.HasRaycast);

        if (!physicsDisabled && scheduled)
        {
            PhysicsScene physicsScene = (PhysicsScene)WheelPhysicsSceneField.GetValue(wheel);
            state.Grounded = physicsScene.Raycast(
                wheel.transform.position,
                -wheel.daGhost.ghostModel.transform.up,
                out state.Hit,
                maximumDistance,
                wheel.raymask);
            state.LastRaycastPosition = wheel.transform.position;
            state.HasRaycast = true;
            WheelHitField.SetValue(wheel, state.Hit);
            WheelGroundedField.SetValue(wheel, state.Grounded);
        }
        else if (physicsDisabled)
        {
            state.Grounded = false;
            WheelGroundedField.SetValue(wheel, false);
        }

        float posX = (float)WheelPosXField.GetValue(wheel);
        float posZ = (float)WheelPosZField.GetValue(wheel);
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
        WheelRpsField.SetValue(wheel, rps);
        WheelRotationField.SetValue(wheel, rotation);

        if (wheel.daGhost.zeepkistPowerUp == 2)
            wheel.offroadWheelModel.Rotate(rotation * Time.deltaTime);
        else if (wheel.daGhost.zeepkistPowerUp != 1)
            wheel.wheelModel.Rotate(rotation * Time.deltaTime);
        return false;
    }

    public static void Tick()
    {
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
        foreach (ParticleBase particle in particles.particlesPool)
        {
            if (particle != null)
                Object.Destroy(particle.gameObject);
        }
        particles.particlesPool.Clear();
        ((List<int>)ParticleFreeListField.GetValue(particles)).Clear();
        var holder = (GameObject?)ParticleHolderField.GetValue(particles);
        if (holder != null)
            Object.Destroy(holder);
        ParticleHolderField.SetValue(particles, null);
        ParticlePopulatingField.SetValue(particles, false);
        ParticleCurrentIndexField.SetValue(particles, 0);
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
        ParticleHolderField.SetValue(particles, holder);
        ParticleCurrentIndexField.SetValue(particles, 0);
        ParticlePopulatingField.SetValue(particles, true);
        ParticlePreviousPositionField.SetValue(particles, particles.transform.position);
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

    private static FieldInfo RequireField(Type type, string name)
        => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ??
           throw new MissingFieldException(type.FullName, name);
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
    public static bool AddInterpolatedStatePrefix(
        NetworkedZeepkistGhost __instance,
        double sentTime,
        ZeepkistNetworking.NetworkTransformState newState,
        List<NetworkedZeepkistGhost.TrackedPosition> ___TrackedPositions,
        ref NetworkedZeepkistGhost.TrackedPosition ___PreviousPosition,
        ref bool ___firstTake)
    {
        if (!PerformanceRuntime.Active || !PerformanceRuntime.Options.EnableInterpolationPooling)
            return true;

        Quaternion stateRotation = __instance.ghostModel.transform.rotation;
        Vector3 eulerAngles = stateRotation.eulerAngles;
        NetworkedZeepkistGhost.TrackedPosition tracked = GhostRuntime.RentTrackedPosition(__instance);
        tracked.SentTime = sentTime;
        tracked.State = newState;

        if (___TrackedPositions.Count > 0)
        {
            NetworkedZeepkistGhost.TrackedPosition last = ___TrackedPositions[___TrackedPositions.Count - 1];
            tracked.StatePosition = last.StatePosition;
            tracked.StateRunTime = last.StateRunTime;
            tracked.StateVelocity = last.StateVelocity;
            tracked.StateZeepkistSteer = last.StateZeepkistSteer;
            tracked.StateInputSteer = last.StateInputSteer;
        }
        else
        {
            tracked.StatePosition = __instance.player.Zeepkist.ghostModel.transform.position;
            tracked.StateRunTime = 0f;
            tracked.StateVelocity = 0;
            tracked.StateZeepkistSteer = 0;
            tracked.StateInputSteer = 0;
        }

        if (newState.HasPositionX) tracked.StatePosition.x = newState.PositionX;
        if (newState.HasPositionY) tracked.StatePosition.y = newState.PositionY;
        if (newState.HasPositionZ) tracked.StatePosition.z = newState.PositionZ;
        if (newState.HasRunTime) tracked.StateRunTime = newState.RunTime;
        if (newState.HasVelocity) tracked.StateVelocity = newState.Velocity;
        if (newState.HasZeepkistSteer) tracked.StateZeepkistSteer = newState.ZeepkistSteer;
        if (newState.HasInputSteer) tracked.StateInputSteer = newState.InputSteer;
        if (newState.HasRotAngleX) eulerAngles.x = newState.RotAngleX;
        if (newState.HasRotAngleY) eulerAngles.y = newState.RotAngleY;
        if (newState.HasRotAngleZ) eulerAngles.z = newState.RotAngleZ;
        stateRotation.eulerAngles = eulerAngles;
        tracked.StateRotation = stateRotation;
        ___TrackedPositions.Add(tracked);
        if (___PreviousPosition == null)
            ___PreviousPosition = tracked;
        if (___firstTake)
            ___firstTake = false;
        return false;
    }

    public static void GhostUpdatePrefix(
        NetworkedZeepkistGhost __instance,
        List<NetworkedZeepkistGhost.TrackedPosition> ___TrackedPositions,
        NetworkedZeepkistGhost.TrackedPosition ___PreviousPosition)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableInterpolationPooling)
            GhostRuntime.BeforeGhostUpdate(__instance, ___TrackedPositions, ___PreviousPosition);
    }

    public static void GhostUpdatePostfix(
        NetworkedZeepkistGhost __instance,
        List<NetworkedZeepkistGhost.TrackedPosition> ___TrackedPositions,
        NetworkedZeepkistGhost.TrackedPosition ___PreviousPosition)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableInterpolationPooling)
            GhostRuntime.AfterGhostUpdate(__instance, ___TrackedPositions, ___PreviousPosition);
    }

    public static void GhostResetPrefix(
        NetworkedZeepkistGhost __instance,
        List<NetworkedZeepkistGhost.TrackedPosition> ___TrackedPositions,
        NetworkedZeepkistGhost.TrackedPosition ___PreviousPosition)
    {
        if (PerformanceRuntime.Active && PerformanceRuntime.Options.EnableInterpolationPooling)
            GhostRuntime.ClearTrackedPositions(__instance, ___TrackedPositions, ___PreviousPosition);
    }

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
    public static bool ParticleUpdatePrefix(GeneralParticles __instance) => GhostRuntime.BeforeParticleUpdate(__instance);
    public static void BridgeStartPostfix(UnityParticlesBridge __instance) => GhostRuntime.RegisterBridge(__instance);
    public static void EmitterStartPostfix(UnityParticleCustomEmitter __instance) => GhostRuntime.EmitterStarting(__instance);
    public static void EmitterSetPrefix(UnityParticleCustomEmitter __instance, bool active) => GhostRuntime.BeforeSetEmitting(__instance, active);
    public static void EmitterSetPostfix(UnityParticleCustomEmitter __instance) => GhostRuntime.AfterSetEmitting(__instance);
    public static void RagdollSetupPostfix(FakeRagdollManagerOnline __instance) => GhostRuntime.UpdateRagdoll(__instance);
    public static void RagdollUpdatePrefix(FakeRagdollManagerOnline __instance) => GhostRuntime.UpdateRagdoll(__instance);
    public static bool WheelUpdatePrefix(Ghost_AnimateWheel_v16 __instance) => GhostRuntime.UpdateWheel(__instance);
}
