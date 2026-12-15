namespace Bulwark.Tests.Sim.Td;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F3.3: BuildRequest through the host pipeline: placement, points, occupancy by enemies/mechs (pure).</summary>
[TestSuite]
public class BuildServiceTest
{
    private static readonly EmplacementTable Buildables = new(new[]
    {
        new EmplacementStats { Id = "build.test_barricade", DisplayName = "B", FootprintX = 1, FootprintZ = 4, Cost = 100, Height = 2f },
        new EmplacementStats { Id = "build.test_turret", DisplayName = "T", FootprintX = 2, FootprintZ = 2, Cost = 300, Height = 2.5f },
    });

    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly TeamPoints Points;
        public readonly EnemySim Enemies;
        public readonly AggroTargets Targets = new();
        public readonly BuildService Build;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();
        public readonly List<StructurePlaced> Placed = new();
        public readonly int Turret = Buildables.IndexOf("build.test_turret");

        public Rig(bool debug = true)
        {
            var hf = BuildGridTest.Terrain();
            World.SetMap(hf, null);
            World.SetBuildZones(new[] { BuildGridTest.Zone });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter });
            Enemies = new EnemySim(types, World, Events);
            Points = new TeamPoints(Events, types, EconomyRules.Default);
            Build = new BuildService(World, null, Events, Buildables, BuildRules.Default)
            {
                CostOverride = new CostField(FlowGrid.Over(hf)), Points = Points, Enemies = Enemies, Targets = Targets,
            };
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            BuildCommands.Register(dispatcher, Build, debug);
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
            Events.Subscribe((in StructurePlaced e) => Placed.Add(e));
        }

        public void Send<T>(T cmd) where T : struct, ICommand
        {
            Sender.Send(cmd);
            Clock.Advance(Clock.TickDelta);
        }

        public BuildRequest At(float x, float z, int type, int rot = 0)
        {
            var p = Build.Preview(type, new Vector3(x, 0, z), rot);
            return new BuildRequest { TypeIndex = (ushort)type, AnchorI = (ushort)p.AnchorI, AnchorJ = (ushort)p.AnchorJ, Rotation = (byte)rot };
        }
    }

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void AcceptedRequestSpendsPointsAndPlaces()
    {
        var rig = new Rig();
        rig.Send(rig.At(-10, -30, rig.Turret));
        AssertThat(rig.Rejected.Count).IsEqual(0);
        AssertThat(rig.Placed.Count).IsEqual(1);
        AssertThat(rig.Points.Balance).IsEqual(200);
        AssertThat(rig.Build.Grid!.Structures.Count).IsEqual(1);
        AssertThat(rig.Placed[0].Owner).IsEqual(PeerIds.Host);
        // The ghost centres the footprint on the aim point.
        AssertThat(rig.Placed[0].Centre.X).IsEqualApprox(-10f, 1.01f);
        AssertThat(rig.Placed[0].Centre.Z).IsEqualApprox(-30f, 1.01f);
    }

    [TestCase]
    public void RejectionsChangeNothing()
    {
        var rig = new Rig();
        rig.Send(rig.At(0, 25, rig.Turret)); // outside the zone
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidPlacement);
        rig.Send(new BuildRequest { TypeIndex = 9 });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidArgument);
        var bad = rig.At(-10, -30, rig.Turret);
        bad.Rotation = 4;
        rig.Send(bad);
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidArgument);
        rig.Points.TrySpend(450);
        rig.Send(rig.At(-10, -30, rig.Turret)); // 50 left, costs 300
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InsufficientPoints);
        AssertThat(rig.Points.Balance).IsEqual(50);
        AssertThat(rig.Placed.Count).IsEqual(0);
    }

    [TestCase]
    public void EnemiesAndMechsOccupyCorpsesDont()
    {
        var rig = new Rig();
        rig.Enemies.Spawn(0, new Vector3(-10, 0, -30));
        rig.Enemies.Step(1f / 30f);
        AssertThat(rig.Build.Preview(rig.Turret, new Vector3(-10, 0, -30), 0).Reason).IsEqual(PlacementReason.Occupied);
        rig.Enemies.Clear();
        AssertThat(rig.Build.Preview(rig.Turret, new Vector3(-10, 0, -30), 0).Reason).IsEqual(PlacementReason.Ok);
        rig.Targets.Add(new AggroTest.FakeTarget { FeetPosition = new Vector3(-10, 0, -30) });
        AssertThat(rig.Build.Preview(rig.Turret, new Vector3(-10, 0, -30), 0).Reason).IsEqual(PlacementReason.Occupied);
    }

    [TestCase]
    public void DebugRemoveOnlyInDebugBuilds()
    {
        foreach (bool debug in new[] { true, false })
        {
            var rig = new Rig(debug);
            rig.Send(rig.At(-10, -30, rig.Turret));
            rig.Send(new DebugRemoveStructureCommand { X = -10, Z = -30 });
            AssertThat(rig.Build.Grid!.Structures.Count).IsEqual(debug ? 0 : 1);
        }
    }
#pragma warning restore GdUnit0501
}
