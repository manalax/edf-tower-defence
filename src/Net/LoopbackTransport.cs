namespace Bulwark.Net;

using System;
using System.Collections.Generic;

/// <summary>
/// In-process transport for single player: the local player is the host (peer 1) and every packet
/// is addressed to itself. Packets are copied into a byte arena on send and delivered on
/// <see cref="Poll"/>, so the same serialise → send → poll → deserialise path as networking runs
/// (ARCHITECTURE §12). Steady state does not allocate once the arenas have grown.
/// </summary>
public sealed class LoopbackTransport : INetTransport
{
    private Queue _pending = new();
    private Queue _delivering = new();

    public int LocalPeerId => PeerIds.Host;

    public bool IsHost => true;

    /// <summary>Total packets sent since construction (debug stat).</summary>
    public long PacketsSent { get; private set; }

    /// <summary>Total bytes sent since construction (debug stat).</summary>
    public long BytesSent { get; private set; }

    public void Send(int toPeer, ReadOnlySpan<byte> data, NetChannel channel)
    {
        if (toPeer != PeerIds.Host)
            throw new ArgumentException($"Loopback has only the host peer ({PeerIds.Host}); got {toPeer}.", nameof(toPeer));
        _pending.Enqueue(LocalPeerId, data, channel);
        PacketsSent++;
        BytesSent += data.Length;
    }

    public int Poll(IPacketReceiver receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);

        // Swap so packets sent from inside a handler are queued for the next poll.
        (_pending, _delivering) = (_delivering, _pending);
        var queue = _delivering;
        int count = queue.Packets.Count;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var p = queue.Packets[i];
                receiver.OnPacket(p.From, queue.Bytes.AsSpan(p.Offset, p.Length), p.Channel);
            }
        }
        finally
        {
            queue.Clear();
        }
        return count;
    }

    private readonly record struct PacketInfo(int From, int Offset, int Length, NetChannel Channel);

    private sealed class Queue
    {
        public readonly List<PacketInfo> Packets = new();
        public byte[] Bytes = new byte[1024];
        private int _used;

        public void Enqueue(int from, ReadOnlySpan<byte> data, NetChannel channel)
        {
            if (_used + data.Length > Bytes.Length)
                Array.Resize(ref Bytes, Math.Max(_used + data.Length, Bytes.Length * 2));
            data.CopyTo(Bytes.AsSpan(_used));
            Packets.Add(new PacketInfo(from, _used, data.Length, channel));
            _used += data.Length;
        }

        public void Clear()
        {
            Packets.Clear();
            _used = 0;
        }
    }
}
