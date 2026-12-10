namespace Bulwark.Mech;

using System;
using System.Collections.Generic;

/// <summary>Host-side receiver of a pilot's validated movement intent.</summary>
public interface IMechInputSink
{
    /// <summary>Applies the latest intent. A jump request stays latched until the mech consumes it.</summary>
    void SetIntent(in MechIntent intent);

    /// <summary>Movement tunables (used by the host to validate aim limits).</summary>
    MechMovementStats Stats { get; }
}

/// <summary>Which mech each peer pilots (host side). One mech per peer.</summary>
public sealed class MechRegistry
{
    private readonly Dictionary<int, IMechInputSink> _byPeer = new();

    public int Count => _byPeer.Count;

    public void Register(int peerId, IMechInputSink mech)
    {
        ArgumentNullException.ThrowIfNull(mech);
        if (!_byPeer.TryAdd(peerId, mech))
            throw new InvalidOperationException($"Peer {peerId} already has a mech.");
    }

    /// <summary>Removes the peer's mech if it is <paramref name="mech"/>.</summary>
    public bool Unregister(int peerId, IMechInputSink mech)
    {
        if (!_byPeer.TryGetValue(peerId, out var current) || !ReferenceEquals(current, mech)) return false;
        return _byPeer.Remove(peerId);
    }

    public bool TryGet(int peerId, out IMechInputSink mech) => _byPeer.TryGetValue(peerId, out mech!);
}
