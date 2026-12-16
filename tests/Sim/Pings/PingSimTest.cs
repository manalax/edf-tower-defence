namespace Bulwark.Tests.Sim.Pings;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Pings;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F4.7: placing, expiry, cap, rate limit, ownership and enemy-attached pings (pure).</summary>
#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
[TestSuite]
public class PingSimTest
{
    private const float Dt = 1f / 30f;

    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly EnemySim Enemies;
        public readonly PingSim Pings;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();
        public readonly List<PingPlaced> Placed = new();
        public readonly List<PingRemoved> Removed = new();

        public Rig()
        {
            World.SetMap(EnemySimTest.Slope(), null);
            World.SetObjectives(new Vector3(0, 0, 80), 14f, new[] { new Vector3(0, 0, -80) });
            Enemies = new EnemySim(new EnemyTypeTable(new[] { EnemySimTest.Skitter }), World, Events);
            Pings = new PingSim(World, Events) { Enemies = Enemies };
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            PingCommands.Register(dispatcher, Pings);
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            Clock.Register(Enemies, -400);
            Clock.Register(Pings, PingSim.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
            Events.Subscribe((in PingPlaced e) => Placed.Add(e));
            Events.Subscribe((in PingRemoved e) => Removed.Add(e));
        }

        public void Send<T>(T cmd) where T : struct, ICommand
        {
            Sender.Send(cmd);
            Clock.Advance(Clock.TickDelta);
        }

        public void Seconds(float s)
        {
            int n = (int)System.MathF.Ceiling(s / Dt);
            for (int i = 0; i < n; i++) Clock.Advance(Clock.TickDelta);
        }

        public void Put(PingType type, Vector3 p, ushort enemy = 0) =>
            Send(new PingRequest { Type = type, Point = p, EnemyNetId = enemy });
    }

    [TestCase]
    public void PlacesAndExpiresAfterLifetime()
    {
        var rig = new Rig();
        rig.Put(PingType.Help, new Vector3(5, 0, 5));
        AssertThat(rig.Placed.Count).IsEqual(1);
        AssertThat(rig.Pings.Pings.Count).IsEqual(1);
        var p = rig.Pings.Pings[0];
        AssertThat(p.Type).IsEqual(PingType.Help);
        AssertThat(p.Owner).IsEqual(PeerIds.Host);
        rig.Seconds(7.5f);
        AssertThat(rig.Pings.Pings.Count).IsEqual(1);
        rig.Seconds(0.7f);
        AssertThat(rig.Pings.Pings.Count).IsEqual(0);
        AssertThat(rig.Removed[^1].Reason).IsEqual(PingRemoveReason.Expired);
    }

    [TestCase]
    public void FourthPingReplacesOldestAndRateLimitApplies()
    {
        var rig = new Rig();
        for (int i = 0; i < 4; i++)
        {
            rig.Put(PingType.Attention, new Vector3(i * 3, 0, 0));
            rig.Seconds(0.55f);
        }
        AssertThat(rig.Rejected.Count).IsEqual(0);
        AssertThat(rig.Pings.Pings.Count).IsEqual(3);
        AssertThat(rig.Pings.Pings[0].Point.X).IsEqual(3f);
        AssertThat(rig.Removed[0].Reason).IsEqual(PingRemoveReason.Replaced);

        rig.Put(PingType.Attention, new Vector3(0, 0, 0));
        rig.Put(PingType.Attention, new Vector3(0, 0, 0)); // one tick later: inside 0.5 s
        AssertThat(rig.Rejected.Count).IsEqual(1);
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.RateLimited);
    }

    [TestCase]
    public void RefusesBadTypeAndOutOfBounds()
    {
        var rig = new Rig();
        rig.Put((PingType)9, new Vector3(0, 0, 0));
        rig.Seconds(0.6f);
        rig.Put(PingType.Help, new Vector3(5000, 0, 0));
        AssertThat(rig.Rejected.Count).IsEqual(2);
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.InvalidArgument);
        AssertThat(rig.Rejected[1].Reason).IsEqual(RejectReason.InvalidPlacement);
        AssertThat(rig.Pings.Pings.Count).IsEqual(0);
    }

    [TestCase]
    public void OnlyTheOwnerRemoves()
    {
        var rig = new Rig();
        rig.Put(PingType.Defend, new Vector3(0, 0, 0));
        int id = rig.Pings.Pings[0].Id;
        AssertThat(rig.Pings.CheckRemove(id, 2)).IsEqual(RejectReason.NotOwner); // a second peer
        AssertThat(rig.Pings.CheckRemove(999, PeerIds.Host)).IsEqual(RejectReason.InvalidTarget);
        rig.Send(new PingRemoveRequest { PingId = id });
        AssertThat(rig.Pings.Pings.Count).IsEqual(0);
        AssertThat(rig.Removed[^1].Reason).IsEqual(PingRemoveReason.Removed);
    }

    [TestCase]
    public void EnemyPingFollowsThenFadesAfterDeath()
    {
        var rig = new Rig();
        ushort id = rig.Enemies.Spawn(0, new Vector3(0, 0, -40));
        rig.Put(PingType.Help, new Vector3(0, 0, -40), id);
        var p = rig.Pings.Pings[0];
        AssertThat(p.Type).IsEqual(PingType.Attack);
        AssertThat(p.EnemyNetId).IsEqual(id);
        var start = p.Point;
        rig.Seconds(2f);
        int slot = rig.Enemies.SlotOf(id);
        AssertThat(p.Point.DistanceTo(rig.Enemies.Position[slot])).IsLess(0.01f);
        AssertThat(p.Point.DistanceTo(start)).IsGreater(3f);

        var deathSpot = rig.Enemies.Position[slot];
        rig.Enemies.Despawn(slot, DespawnReason.Killed);
        rig.Seconds(Dt * 2);
        AssertThat(p.Killed).IsTrue();
        AssertThat(p.EnemyNetId).IsEqual((ushort)0);
        AssertThat(p.Point.DistanceTo(deathSpot)).IsLess(0.5f);
        rig.Seconds(1.2f);
        AssertThat(rig.Pings.Pings.Count).IsEqual(1);
        rig.Seconds(0.5f);
        AssertThat(rig.Pings.Pings.Count).IsEqual(0);
    }

    [TestCase]
    public void DeadEnemyIdPlacesUnattached()
    {
        var rig = new Rig();
        rig.Put(PingType.BuildHere, new Vector3(3, 0, 3), 4242);
        var p = rig.Pings.Pings[0];
        AssertThat(p.EnemyNetId).IsEqual((ushort)0);
        AssertThat(p.Type).IsEqual(PingType.BuildHere);
    }
}
#pragma warning restore GdUnit0501
