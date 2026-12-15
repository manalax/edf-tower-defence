namespace Bulwark.Tests.Sim.Td;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F3.4: emplacements deploy, fight, upgrade, sell, break; barricades block and get bitten (pure).</summary>
[TestSuite]
public class EmplacementSimTest
{
    private const float Dt = 1f / 30f;

    internal static EmplacementStats Autocannon => new()
    {
        Id = "emplacement.autocannon", DisplayName = "AC", Kind = EmplacementKind.Turret, FootprintX = 2, FootprintZ = 2, Cost = 300,
        Height = 2.5f, DeploySeconds = 3f, BreachCost = 400f,
        Tiers = new[]
        {
            new EmplacementTier { UpgradeCost = 0, Hp = 1500, Range = 40, FireInterval = 1f / 3f, Damage = 40, ProjectileSpeed = 300, Spread = 0.01f, Impulse = 1.5f },
            new EmplacementTier { UpgradeCost = 200, Hp = 2200, Range = 45, FireInterval = 0.25f, Damage = 50, ProjectileSpeed = 300, Spread = 0.01f, Impulse = 1.5f },
            new EmplacementTier { UpgradeCost = 350, Hp = 3000, Range = 50, FireInterval = 0.2f, Damage = 60, ProjectileSpeed = 300, Spread = 0.01f, Impulse = 1.5f },
        },
    };

    internal static EmplacementStats Barricade => new()
    {
        Id = "emplacement.barricade", DisplayName = "Wall", Kind = EmplacementKind.Barricade, FootprintX = 1, FootprintZ = 4, Cost = 100,
        Height = 2.2f, DeploySeconds = 3f, BreachCost = 40f,
        Tiers = new[]
        {
            new EmplacementTier { UpgradeCost = 0, Hp = 3000, KineticArmour = 200 },
            new EmplacementTier { UpgradeCost = 75, Hp = 5000, KineticArmour = 300 },
            new EmplacementTier { UpgradeCost = 125, Hp = 8000, KineticArmour = 400 },
        },
    };

    internal sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly AggroTargets Targets = new();
        public readonly TeamPoints Points;
        public readonly EnemySim Enemies;
        public readonly CorpseSim Corpses;
        public readonly ProjectilePool Pool = new(2048);
        public readonly ProjectileSystem Projectiles;
        public readonly FlowFieldService Flow;
        public readonly BuildService Build;
        public readonly EmplacementSim Emplacements;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();
        public readonly List<EnemyKilled> Kills = new();
        public readonly int AutocannonType, BarricadeType;
        public readonly Vector3 Goal = new(0, 0, -45);

        public readonly EnemyProjectiles Globs;

        public Rig(System.Action<CostField>? statics = null, EnemyStats[]? enemyTypes = null)
        {
            var hf = BuildGridTest.Terrain();
            World.SetMap(hf, null);
            World.SetObjectives(Goal, 6f, new[] { new Vector3(0, 0, 40) });
            World.SetBuildZones(new[] { BuildGridTest.Zone });
            var types = new EnemyTypeTable(enemyTypes ?? new[] { EnemySimTest.Skitter });
            Enemies = new EnemySim(types, World, Events) { Targets = Targets };
            Corpses = new CorpseSim(types, World, Events) { Enemies = Enemies };
            Enemies.Piles = Corpses;
            Projectiles = new ProjectileSystem(Pool, World, Events, collideWithStatics: false)
            {
                Combat = new CombatTargets { Enemies = Enemies, Corpses = Corpses },
            };
            Points = new TeamPoints(Events, types, EconomyRules.Default);
            Flow = new FlowFieldService(World);
            var cost = new CostField(FlowGrid.Over(hf));
            statics?.Invoke(cost);
            Flow.SetMap(cost, Goal.X, Goal.Z, 6f);
            Flow.WaitForPending();
            Flow.SimTick(0, Dt);
            var table = new EmplacementTable(new[] { Autocannon, Barricade });
            AutocannonType = table.IndexOf("emplacement.autocannon");
            BarricadeType = table.IndexOf("emplacement.barricade");
            Build = new BuildService(World, Flow, Events, table, BuildRules.Default) { Points = Points, Enemies = Enemies, Targets = Targets };
            Emplacements = new EmplacementSim(Build, World, Events)
            {
                Targets = Targets, Flow = Flow, Enemies = Enemies, Pool = Pool, Points = Points,
            };
            Enemies.Blockers = Emplacements;
            Globs = new EnemyProjectiles(World, Events) { Targets = Targets, Enemies = Enemies, Corpses = Corpses };
            Enemies.ProjectileSpawner = Globs;
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            BuildCommands.Register(dispatcher, Build, true);
            EmplacementCommands.Register(dispatcher, Emplacements);
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
            Events.Subscribe((in EnemyKilled e) => Kills.Add(e));
        }

        public void Tick()
        {
            Clock.Advance(Clock.TickDelta); // commands
            Flow.SimTick(0, Dt);
            Enemies.Step(Dt);
            Corpses.Step(Dt);
            Emplacements.SimTick(0, Dt);
            Projectiles.Step(Dt);
            Globs.SimTick(0, Dt);
        }

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) Tick();
        }

        public void Send<T>(T cmd) where T : struct, ICommand
        {
            Sender.Send(cmd);
            Clock.Advance(Clock.TickDelta);
        }

        public Emplacement Place(int type, float x, float z, int rot = 0)
        {
            var p = Build.Preview(type, new Vector3(x, 0, z), rot);
            AssertThat(p.Reason).OverrideFailureMessage($"placing at ({x},{z}): {p.Reason}").IsEqual(PlacementReason.Ok);
            int before = Emplacements.Count;
            Send(new BuildRequest { TypeIndex = (ushort)type, AnchorI = (ushort)p.AnchorI, AnchorJ = (ushort)p.AnchorJ, Rotation = (byte)rot });
            AssertThat(Emplacements.Count).IsEqual(before + 1);
            return Emplacements.All[^1];
        }

        public void FinishDeploy()
        {
            for (int i = 0; i < 100; i++) Tick();
            Flow.WaitForPending();
            Flow.SimTick(0, Dt);
        }
    }

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void AutocannonDeploysThenKillsWithCredit()
    {
        var rig = new Rig();
        var ac = rig.Place(rig.AutocannonType, -10, -30);
        AssertThat(rig.Points.Balance).IsEqual(200);
        AssertThat(rig.Targets.ById(EmplacementSim.TargetIdBase + ac.Id)).IsNotNull();
        AssertThat(rig.Targets.ById(EmplacementSim.TargetIdBase + ac.Id)!.Kind).IsEqual(TargetKind.Emplacement);
        for (int i = 0; i < 12; i++) rig.Enemies.Spawn(0, new Vector3(-30 + 2 * i, 0, -20));
        rig.Ticks(80); // 2.67 s: still deploying
        AssertThat(ac.Deployed).IsFalse();
        AssertThat(ac.Brain!.Shots).IsEqual(0L);
        AssertThat(rig.Flow.Cost!.HasBlocker(EmplacementSim.BlockerIdBase + ac.Id)).IsFalse();
        rig.Ticks(20);
        AssertThat(ac.Deployed).IsTrue();
        AssertThat(rig.Flow.Cost!.HasBlocker(EmplacementSim.BlockerIdBase + ac.Id)).IsTrue();
        long shots0 = ac.Brain.Shots;
        rig.Ticks(90);
        AssertThat(ac.Brain.Shots - shots0).IsBetween(7L, 10L); // ~3 / s once it has a target
        rig.Ticks(150);
        int src = EmplacementSim.SourceIdOf(ac.Id);
        int mine = rig.Kills.FindAll(k => k.KillerId == src).Count;
        AssertThat(mine).IsGreater(2);
        long value = rig.Points.KillValue(0);
        AssertThat(rig.Points.EarnedBy(src)).IsEqual(value * mine);
        AssertThat(rig.Points.EarnedViaOwned(PeerIds.Host)).IsEqual(value * mine);
        AssertThat(rig.Points.EarnedByEmplacements).IsEqual(value * mine);
    }

    [TestCase]
    public void UpgradesSpendAndStopAtTierThree()
    {
        var rig = new Rig();
        var ac = rig.Place(rig.AutocannonType, -10, -30);
        rig.Send(new UpgradeRequest { StructureId = ac.Id }); // still deploying
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidState);
        rig.FinishDeploy();
        ac.Hp = 750; // half
        rig.Send(new UpgradeRequest { StructureId = ac.Id });
        AssertThat(ac.Tier).IsEqual(1);
        AssertThat(ac.MaxHp).IsEqual(2200f);
        AssertThat(ac.Hp).IsEqualApprox(1100f, 0.01f); // keeps its fraction
        AssertThat(rig.Points.Balance).IsEqual(0);
        rig.Send(new UpgradeRequest { StructureId = ac.Id });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InsufficientPoints);
        rig.Points.Award(1000, PointsReason.Debug, 1);
        rig.Send(new UpgradeRequest { StructureId = ac.Id });
        AssertThat(ac.Tier).IsEqual(2);
        AssertThat(ac.TierStats.Range).IsEqual(50f);
        AssertThat(ac.TotalSpent).IsEqual(850);
        rig.Send(new UpgradeRequest { StructureId = ac.Id });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidState);
        rig.Send(new UpgradeRequest { StructureId = 999 });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidTarget);
    }

    [TestCase]
    public void SellRefundsHalfOfTotalSpentAndFreesTheCells()
    {
        var rig = new Rig();
        var ac = rig.Place(rig.AutocannonType, -10, -30);
        rig.FinishDeploy();
        rig.Points.Award(1000, PointsReason.Debug, 1);
        rig.Send(new UpgradeRequest { StructureId = ac.Id }); // total spent 500
        int before = rig.Points.Balance;
        rig.Send(new SellRequest { StructureId = ac.Id });
        AssertThat(rig.Points.Balance - before).IsEqual(250);
        AssertThat(rig.Emplacements.Count).IsEqual(0);
        AssertThat(rig.Build.Grid!.Structures.Count).IsEqual(0);
        AssertThat(rig.Targets.ById(EmplacementSim.TargetIdBase + ac.Id)).IsNull();
        AssertThat(rig.Flow.Cost!.HasBlocker(EmplacementSim.BlockerIdBase + ac.Id)).IsFalse();
        AssertThat(rig.Build.Preview(rig.AutocannonType, new Vector3(-10, 0, -30), 0).Reason).IsEqual(PlacementReason.Ok);
        rig.Send(new SellRequest { StructureId = ac.Id });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidTarget);
        rig.Emplacements.PrepPhase = true;
        var wall = rig.Place(rig.BarricadeType, -20, -30);
        before = rig.Points.Balance;
        rig.Emplacements.Sell(wall.Id, 1);
        AssertThat(rig.Points.Balance - before).IsEqual(75); // prep: 75%
    }

    [TestCase]
    public void DestroyedFreesEverythingWithoutRefund()
    {
        var rig = new Rig();
        var ac = rig.Place(rig.AutocannonType, -10, -30);
        rig.FinishDeploy();
        int destroyed = 0;
        rig.Events.Subscribe((in EmplacementDestroyed _) => destroyed++);
        int before = rig.Points.Balance;
        ac.Target.ApplyDamage(new DamageResult(5000f, 0f), ac.Centre, Vector3.Forward, 0);
        AssertThat(destroyed).IsEqual(1);
        AssertThat(rig.Points.Balance).IsEqual(before);
        AssertThat(rig.Emplacements.Count).IsEqual(0);
        AssertThat(rig.Build.Grid!.Structures.Count).IsEqual(0);
        AssertThat(rig.Flow.Cost!.HasBlocker(EmplacementSim.BlockerIdBase + ac.Id)).IsFalse();
    }

    [TestCase]
    public void OpenFieldWallIsWalkedAroundNotBitten()
    {
        var rig = new Rig();
        // An 8 m wall across the straight route in open ground: the detour is cheaper than the 40 m breach (F3.5).
        var wall = rig.Place(rig.BarricadeType, 0, -30, 1);
        rig.FinishDeploy();
        AssertThat(rig.Targets.ById(EmplacementSim.TargetIdBase + wall.Id)!.Kind).IsEqual(TargetKind.Blocker);
        for (int i = 0; i < 6; i++) rig.Enemies.Spawn(0, new Vector3(-2 + i * 0.8f, 0, -20));
        float wallZ = wall.Centre.Z;
        bool passed = false;
        for (int t = 0; t < 10 * 30; t++)
        {
            rig.Tick();
            for (int k = 0; k < rig.Enemies.Count; k++)
            {
                int s = rig.Enemies.ActiveSlot(k);
                var p = rig.Enemies.Position[s];
                AssertThat(rig.Enemies.TargetId[s]).IsNotEqual(EmplacementSim.TargetIdBase + wall.Id);
                if (System.MathF.Abs(p.X - wall.Centre.X) < 3.5f && p.Z < wallZ - 1f && p.Z > wallZ - 3f)
                    AssertThat(System.MathF.Abs(p.X - wall.Centre.X)).IsGreater(4f); // never through it
                passed |= p.Z < wallZ - 6f;
            }
        }
        AssertThat(passed).IsTrue();
        AssertThat(wall.Hp).IsEqual(3000f);
    }
#pragma warning restore GdUnit0501
}
