namespace Bulwark.Net;

using System;

/// <summary>Delivery guarantee requested for a packet. Loopback treats both as reliable and ordered.</summary>
public enum NetChannel : byte
{
    /// <summary>Reliable, ordered: commands, spawn/death events, lobby.</summary>
    Reliable = 0,

    /// <summary>Unreliable, latest-wins: snapshots, input streams.</summary>
    Unreliable = 1,
}

/// <summary>Well-known peer ids. Matches Godot's multiplayer convention (server = 1).</summary>
public static class PeerIds
{
    public const int Host = 1;
}

/// <summary>Receives packets drained by <see cref="INetTransport.Poll"/>. The span is only valid during the call.</summary>
public interface IPacketReceiver
{
    void OnPacket(int fromPeer, ReadOnlySpan<byte> data, NetChannel channel);
}

/// <summary>
/// Moves opaque byte packets between peers (ARCHITECTURE §8.1). Implementations: Loopback (single
/// player), ENet (M6), Steam (M6). Sending copies the bytes; delivery happens only inside
/// <see cref="Poll"/>, so packets never arrive in the middle of a sim tick.
/// </summary>
public interface INetTransport
{
    int LocalPeerId { get; }

    bool IsHost { get; }

    void Send(int toPeer, ReadOnlySpan<byte> data, NetChannel channel);

    /// <summary>Delivers every packet queued before this call. Packets sent while polling arrive next poll.</summary>
    /// <returns>The number of packets delivered.</returns>
    int Poll(IPacketReceiver receiver);
}
