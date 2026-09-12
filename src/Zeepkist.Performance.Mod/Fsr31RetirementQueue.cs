using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist
{
    /// <summary>Main-thread only. Retain this owner through camera switches and poll
    /// Collect each Update until empty. Never force-release on a timeout/device fault.</summary>
    public sealed class Fsr31RetirementQueue : IDisposable
    {
        private readonly List<Fsr31RenderSession> _pending = new List<Fsr31RenderSession>();
        public int PendingCount => _pending.Count;
        public bool CanAllocateReplacement => _pending.Count < 4;
        public void Retire(Fsr31RenderSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (_pending.Contains(session)) return;
            session.RequestRetirement();
            // Retain first, including when a device/fence query throws. Fault is not completion.
            _pending.Add(session);
            Collect();
        }
        public void Collect()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
                if (_pending[i].TryRelease()) _pending.RemoveAt(i);
        }
        public void Dispose()
        {
            Collect();
            if (_pending.Count != 0) throw new InvalidOperationException("FSR GPU retirement is pending; keep polling this owner before unloading its shaders/library.");
        }
    }
}
