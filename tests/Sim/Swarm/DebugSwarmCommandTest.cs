namespace Bulwark.Tests.Sim.Swarm;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.1: debug swarm keys go through the command pipeline and are host-validated.</summary>
[TestSuite]
public class DebugSwarmCommandTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly EnemySim Enemies;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();

        public Rig(bool debugBuild, bool withSpawnPoint = true)
        {
            World.SetMap(EnemySimTest.Slope(), null);
            World.SetObjectives(new Vector3(0, 0, 80), 14f, withSpawnPoint ? new[] { new Vector3(0, 0, -80) } : null);
            Enemies = new EnemySim(new EnemyTypeTable(new[] { EnemySimTest.Skitter, Bulwark.Tests.Sim.Projectiles.EnemyProjectilesTest.Spitter }), World, Events);
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            SwarmCommands.Register(dispatcher, Enemies, World, debugBuild, new byte[] { 0, 1 }); // kinds: Skitter, Spitter
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
        }

        public void Send(DebugSwarmAction action, ushort count, byte kind = 0)
        {
            Sender.Send(new DebugSwarmCommand { Action = action, Count = count, Kind = kind });
            Clock.Advance(Clock.TickDelta);
        }
    }

    [TestCase]
    public void SpawnsBurstsAtTheSpawnPointAndClears()
    {
        var rig = new Rig(debugBuild: true);
        rig.Send(DebugSwarmAction.SpawnBurst, 100);
        AssertThat(rig.Enemies.Count).IsEqual(100);
        var p = rig.Enemies.Position[rig.Enemies.ActiveSlot(0)];
        AssertThat(new Vector2(p.X, p.Z + 80).Length()).IsLessEqual(SwarmCommands.BurstScatter + 1e-3f);
        rig.Send(DebugSwarmAction.SpawnBurst, 500);
        AssertThat(rig.Enemies.Count).IsEqual(600);
        rig.Send(DebugSwarmAction.Clear, 0);
        AssertThat(rig.Enemies.Count).IsEqual(0);
        AssertThat(rig.Rejected.Count).IsEqual(0);
    }

    [TestCase]
    public void KindPicksTheEnemyType()
    {
        var rig = new Rig(debugBuild: true);
        rig.Send(DebugSwarmAction.SpawnBurst, 10, kind: 1);
        AssertThat(rig.Enemies.Count).IsEqual(10);
        AssertThat(rig.Enemies.Types[rig.Enemies.TypeId[rig.Enemies.ActiveSlot(0)]].Id).IsEqual("enemy.spitter");
        rig.Send(DebugSwarmAction.SpawnBurst, 10, kind: 7);
        AssertThat(rig.Enemies.Count).IsEqual(10);
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.InvalidArgument);
    }

    [TestCase]
    public void RejectedOutsideDebugBuildsAndWhenInvalid()
    {
        var release = new Rig(debugBuild: false);
        release.Send(DebugSwarmAction.SpawnBurst, 100);
        AssertThat(release.Enemies.Count).IsEqual(0);
        AssertThat(release.Rejected[0].Reason).IsEqual(RejectReason.NotPermitted);

        var rig = new Rig(debugBuild: true);
        rig.Send(DebugSwarmAction.SpawnBurst, SwarmCommands.MaxBurst + 1);
        rig.Send(DebugSwarmAction.SpawnBurst, 0);
        rig.Send((DebugSwarmAction)99, 5);
        AssertThat(rig.Enemies.Count).IsEqual(0);
        AssertThat(rig.Rejected.Count).IsEqual(3);

        var noSpawn = new Rig(debugBuild: true, withSpawnPoint: false);
        noSpawn.Send(DebugSwarmAction.SpawnBurst, 10);
        AssertThat(noSpawn.Rejected[0].Reason).IsEqual(RejectReason.InvalidState);
    }
#pragma warning restore GdUnit0501
}
