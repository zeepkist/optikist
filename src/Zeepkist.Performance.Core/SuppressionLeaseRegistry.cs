using System;
using System.Collections.Generic;

namespace ZeepCentraal.ZeepkistPerformance;

public sealed class SuppressionLeaseRegistry
{
    private readonly Dictionary<string, int> _owners = new Dictionary<string, int>(StringComparer.Ordinal);
    private int _leaseCount;

    public bool IsActive => _leaseCount != 0;

    public bool Acquire(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
            throw new ArgumentException("Suppression owner ID cannot be empty.", nameof(ownerId));

        bool becameActive = _leaseCount == 0;
        _owners.TryGetValue(ownerId, out int ownerLeases);
        _owners[ownerId] = ownerLeases + 1;
        _leaseCount++;
        return becameActive;
    }

    public bool Release(string ownerId)
    {
        if (!_owners.TryGetValue(ownerId, out int ownerLeases))
            return false;

        if (ownerLeases == 1)
            _owners.Remove(ownerId);
        else
            _owners[ownerId] = ownerLeases - 1;
        _leaseCount--;
        return _leaseCount == 0;
    }

    public void Clear()
    {
        _owners.Clear();
        _leaseCount = 0;
    }
}
