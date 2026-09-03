using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrProbeSuspension
{
    private static readonly FieldInfo? RealtimeProbeField = typeof(SkyboxManager).GetField(
        "reflectionProbe_realTime",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private ReflectionProbe? _probe;
    private ProbeSnapshot _snapshot;
    private bool _ownsState;

    public void Enforce()
    {
        ReflectionProbe? current = ResolveProbe();
        if (current == null)
        {
            Restore();
            return;
        }

        if (_probe != current)
        {
            Restore();
            _probe = current;
            _snapshot = new ProbeSnapshot(current);
            _ownsState = true;
        }

        if (current.enabled)
            current.enabled = false;
    }

    public void Restore()
    {
        if (_ownsState && _probe != null)
            _snapshot.Restore(_probe);
        _probe = null;
        _ownsState = false;
    }

    private static ReflectionProbe? ResolveProbe()
    {
        SkyboxManager manager = SkyboxManager.Current;
        return manager == null || RealtimeProbeField == null
            ? null
            : RealtimeProbeField.GetValue(manager) as ReflectionProbe;
    }

    private readonly struct ProbeSnapshot
    {
        private readonly bool _active;
        private readonly bool _enabled;
        private readonly ReflectionProbeRefreshMode _refreshMode;
        private readonly ReflectionProbeTimeSlicingMode _timeSlicingMode;
        private readonly Vector3 _position;

        public ProbeSnapshot(ReflectionProbe probe)
        {
            _active = probe.gameObject.activeSelf;
            _enabled = probe.enabled;
            _refreshMode = probe.refreshMode;
            _timeSlicingMode = probe.timeSlicingMode;
            _position = probe.transform.position;
        }

        public void Restore(ReflectionProbe probe)
        {
            probe.transform.position = _position;
            probe.refreshMode = _refreshMode;
            probe.timeSlicingMode = _timeSlicingMode;
            probe.enabled = _enabled;
            if (probe.gameObject.activeSelf != _active)
                probe.gameObject.SetActive(_active);
        }
    }
}
