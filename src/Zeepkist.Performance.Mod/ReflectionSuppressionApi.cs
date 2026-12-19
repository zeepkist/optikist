using System;

namespace ZeepCentraal.Optikist;

public static class ReflectionSuppressionApi
{
    private static readonly object Gate = new object();
    private static readonly SuppressionLeaseRegistry Registry = new SuppressionLeaseRegistry();

    public static bool IsSuppressed
    {
        get
        {
            lock (Gate)
                return Registry.IsActive;
        }
    }

    public static IDisposable Acquire(string ownerId)
    {
        bool notify;
        lock (Gate)
            notify = Registry.Acquire(ownerId);
        if (notify && PerformanceRuntime.Active && FeatureAvailability.Available(Feature.Reflections))
            ReflectionRuntime.SetExternalSuppression(true);
        return new Lease(ownerId);
    }

    internal static void Shutdown()
    {
        lock (Gate)
            Registry.Clear();
    }

    private static void Release(string ownerId)
    {
        bool notify;
        lock (Gate)
            notify = Registry.Release(ownerId);
        if (notify && PerformanceRuntime.Active && FeatureAvailability.Available(Feature.Reflections))
            ReflectionRuntime.SetExternalSuppression(false);
    }

    private sealed class Lease : IDisposable
    {
        private string? _ownerId;

        public Lease(string ownerId) => _ownerId = ownerId;

        public void Dispose()
        {
            string? ownerId = _ownerId;
            if (ownerId == null)
                return;
            _ownerId = null;
            Release(ownerId);
        }
    }
}
