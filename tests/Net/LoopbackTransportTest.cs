namespace Bulwark.Tests.Net;

using System;
using System.Collections.Generic;
using Bulwark.Net;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class LoopbackTransportTest
{
    private sealed class Collector : IPacketReceiver
    {
        public readonly List<(int From, byte[] Data, NetChannel Channel)> Packets = new();
        public Action? OnReceive;

        public void OnPacket(int fromPeer, ReadOnlySpan<byte> data, NetChannel channel)
        {
            Packets.Add((fromPeer, data.ToArray(), channel));
            OnReceive?.Invoke();
        }
    }

    [TestCase]
    public void LocalPeerIsHost()
    {
        var t = new LoopbackTransport();
        AssertThat(t.IsHost).IsTrue();
        AssertThat(t.LocalPeerId).IsEqual(PeerIds.Host);
    }

    [TestCase]
    public void PacketsArriveOnlyOnPollInOrder()
    {
        var t = new LoopbackTransport();
        var c = new Collector();
        t.Send(PeerIds.Host, new byte[] { 1 }, NetChannel.Reliable);
        t.Send(PeerIds.Host, new byte[] { 2, 2 }, NetChannel.Unreliable);
        AssertThat(c.Packets.Count).IsEqual(0);

        AssertThat(t.Poll(c)).IsEqual(2);
        AssertThat(c.Packets[0].Data).ContainsExactly((byte)1);
        AssertThat(c.Packets[0].From).IsEqual(PeerIds.Host);
        AssertThat(c.Packets[1].Data).ContainsExactly((byte)2, (byte)2);
        AssertThat(c.Packets[1].Channel).IsEqual(NetChannel.Unreliable);
        AssertThat(t.Poll(c)).IsEqual(0);
    }

    [TestCase]
    public void SendCopiesTheBytes()
    {
        var t = new LoopbackTransport();
        var c = new Collector();
        var buffer = new byte[] { 9, 9 };
        t.Send(PeerIds.Host, buffer, NetChannel.Reliable);
        buffer[0] = 0;
        t.Poll(c);
        AssertThat(c.Packets[0].Data).ContainsExactly((byte)9, (byte)9);
    }

    [TestCase]
    public void PacketSentWhilePollingArrivesNextPoll()
    {
        var t = new LoopbackTransport();
        var c = new Collector();
        bool replied = false;
        c.OnReceive = () =>
        {
            if (replied) return;
            replied = true;
            t.Send(PeerIds.Host, new byte[] { 2 }, NetChannel.Reliable);
        };
        t.Send(PeerIds.Host, new byte[] { 1 }, NetChannel.Reliable);

        AssertThat(t.Poll(c)).IsEqual(1);
        AssertThat(t.Poll(c)).IsEqual(1);
        AssertThat(c.Packets[1].Data).ContainsExactly((byte)2);
    }

    [TestCase]
    public void LargePacketsGrowTheArena()
    {
        var t = new LoopbackTransport();
        var c = new Collector();
        var big = new byte[5000];
        big[4999] = 77;
        t.Send(PeerIds.Host, big, NetChannel.Reliable);
        t.Send(PeerIds.Host, big, NetChannel.Reliable);
        t.Poll(c);
        AssertThat(c.Packets.Count).IsEqual(2);
        AssertThat(c.Packets[1].Data.Length).IsEqual(5000);
        AssertThat(c.Packets[1].Data[4999]).IsEqual((byte)77);
        AssertThat(t.BytesSent).IsEqual(10000L);
    }

    [TestCase]
    public void SendingToUnknownPeerThrows()
    {
        var t = new LoopbackTransport();
        AssertThrown(() => t.Send(2, new byte[] { 1 }, NetChannel.Reliable)).IsInstanceOf<ArgumentException>();
    }
}
