using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class RemoteWheelJobs
{
    private sealed class Slot
    {
        public Ghost_AnimateWheel_v16 Wheel = null!;
        public GhostRuntime.WheelState State = null!;
        public PhysicsScene Scene;
        public Vector3 Origin, Direction;
        public float Distance, Radius, OriginalDistance;
        public int Mask, Frame, Generation;
        public byte Powerup;
    }
    private sealed class Batch : IDisposable
    {
        public readonly Slot[] Slots = CreateSlots();
        public NativeArray<RaycastCommand> Commands;
        public NativeArray<RaycastHit> Hits;
        public JobHandle Handle;
        public bool Scheduled;
        public int Count;
        private static Slot[] CreateSlots()
        {
            var slots = new Slot[JobBatchPolicy.RemoteWheelThreshold];
            for (int i = 0; i < slots.Length; i++) slots[i] = new Slot();
            return slots;
        }
        public void Complete()
        {
            if (!Scheduled) return;
            Handle.Complete(); Scheduled = false;
        }
        public void Dispose()
        {
            Complete();
            if (Commands.IsCreated) Commands.Dispose();
            if (Hits.IsCreated) Hits.Dispose();
            foreach (Slot slot in Slots) { slot.State = null!; slot.Wheel = null!; }
            Count = 0;
        }
    }
    private static readonly List<Batch> Batches = new List<Batch>();
    private static int _batch, _generation;
    private static bool _validated, _failed;
    public static bool Enabled => _validated && !_failed && PerformanceRuntime.Active && PerformanceRuntime.Options.EnableRemoteWheelJobs;
    public static void Configure(bool validated) { _failed = false; _validated = validated; }
    public static void ValidateEngine()
    {
        foreach (PatchMethodContract contract in PatchContracts.WheelEngineMethods)
        {
            MethodBase[] members = contract.Name == ".ctor" ? typeof(RaycastCommand).GetConstructors().Cast<MethodBase>().ToArray() :
                typeof(RaycastCommand).GetMethods().Where(method => method.Name == contract.Name).Cast<MethodBase>().ToArray();
            MethodBase? member = members.SingleOrDefault(method => method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)).SequenceEqual(contract.Arguments));
            if (member == null || member.IsStatic != contract.IsStatic ||
                (member is MethodInfo info ? TypeName(info.ReturnType) : "System.Void") != contract.ReturnType)
                throw new MissingMethodException(contract.TypeName + "." + contract.Name + "(" + string.Join(",", contract.Arguments) + ")");
        }
    }
    private static string TypeName(Type type)
        => type.IsGenericType ? type.GetGenericTypeDefinition().FullName + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">" : type.FullName!;
    public static void StartPostfix(Ghost_AnimateWheel_v16 __instance)
    {
        GhostRuntime.ResetWheel(__instance);
        if (!Enabled) return;
        RemoteWheelOwner owner = __instance.GetComponent<RemoteWheelOwner>();
        if (owner == null) owner = __instance.gameObject.AddComponent<RemoteWheelOwner>();
        owner.Wheel = __instance;
    }
    public static void Enqueue(Ghost_AnimateWheel_v16 wheel, GhostRuntime.WheelState state,
        PhysicsScene scene, float distance, float radius, float originalDistance)
    {
        if (_batch == Batches.Count) Batches.Add(new Batch());
        Batch batch = Batches[_batch];
        Slot slot = batch.Slots[batch.Count++];
        slot.Wheel = wheel; slot.State = state; slot.Scene = scene;
        slot.Origin = wheel.transform.position; slot.Direction = -wheel.daGhost.ghostModel.transform.up;
        slot.Mask = wheel.raymask; slot.Distance = distance; slot.Radius = radius; slot.OriginalDistance = originalDistance;
        slot.Frame = Time.frameCount; slot.Generation = _generation; slot.Powerup = wheel.daGhost.zeepkistPowerUp;
        if (!JobBatchPolicy.UseJobs(batch.Count, JobBatchPolicy.RemoteWheelThreshold)) return;
        try
        {
            if (!batch.Commands.IsCreated)
            {
                batch.Commands = new NativeArray<RaycastCommand>(batch.Slots.Length, Allocator.Persistent);
                batch.Hits = new NativeArray<RaycastHit>(batch.Slots.Length, Allocator.Persistent);
            }
            for (int i = 0; i < batch.Count; i++)
            {
                Slot ray = batch.Slots[i];
                batch.Commands[i] = new RaycastCommand(ray.Scene, ray.Origin, ray.Direction, ray.Distance, ray.Mask, 1);
                batch.Hits[i] = default;
            }
            batch.Handle = RaycastCommand.ScheduleBatch(batch.Commands, batch.Hits, 16, default);
            batch.Scheduled = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            PerformanceRuntime.Logger.LogWarning("Remote wheel jobs restored synchronous queries: " + exception.GetBaseException().Message);
        }
        _batch++;
    }
    public static void Flush()
    {
        // Complete every scheduled query before touching engine objects or disposing any buffer.
        foreach (Batch batch in Batches) batch.Complete();
        foreach (Batch batch in Batches)
        {
            for (int i = 0; i < batch.Count; i++)
            {
                Slot slot = batch.Slots[i];
                Ghost_AnimateWheel_v16 wheel = slot.Wheel;
                try
                {
                    if (wheel == null || !JobBatchPolicy.CanApply(slot.Generation, _generation, slot.Frame, Time.frameCount,
                            wheel.isActiveAndEnabled) || wheel.daGhost == null) { slot.State.HasRaycast = false; continue; }
                    if (wheel.daGhost.zeepkistPowerUp != slot.Powerup) { slot.State.HasRaycast = false; continue; }
                    bool disabled = PlayerManager.Instance == null || PlayerManager.Instance.instellingen.Settings.online_disable_physics;
                    RaycastHit hit = default;
                    bool grounded = false;
                    if (!disabled)
                    {
                        if (batch.Hits.IsCreated && batch.Count == batch.Slots.Length && !_failed)
                        { hit = batch.Hits[i]; grounded = hit.collider != null; }
                        else grounded = slot.Scene.Raycast(slot.Origin, slot.Direction, out hit, slot.Distance, slot.Mask);
                    }
                    GhostRuntime.CommitWheelHit(wheel, slot.State, hit, grounded, slot.Origin);
                    GhostRuntime.ApplyWheelVisuals(wheel, slot.State, slot.Radius, slot.OriginalDistance);
                }
                finally { slot.Wheel = null!; slot.State = null!; }
            }
            batch.Count = 0;
        }
        _batch = 0;
    }
    public static void OwnerDestroyed(Ghost_AnimateWheel_v16 wheel)
    {
        // Teardown may occur before LateUpdate, so physics jobs cannot remain outstanding.
        foreach (Batch batch in Batches) batch.Complete();
        if (wheel != null) GhostRuntime.ResetWheel(wheel);
    }
    public static void OnOptionsChanged()
    {
        Release();
        _failed = false;
    }
    public static void Release()
    {
        _generation++;
        foreach (Batch batch in Batches)
        {
            batch.Complete();
            for (int i = 0; i < batch.Count; i++) batch.Slots[i].State.HasRaycast = false;
            batch.Dispose();
        }
        Batches.Clear(); _batch = 0;
    }
    public static void Shutdown() { Release(); _validated = false; }
}
internal sealed class RemoteWheelOwner : MonoBehaviour
{
    internal Ghost_AnimateWheel_v16 Wheel = null!;
    private void OnDisable() => RemoteWheelJobs.OwnerDestroyed(Wheel);
    private void OnDestroy() => RemoteWheelJobs.OwnerDestroyed(Wheel);
}
