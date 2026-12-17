namespace Bulwark.Tests.Sim.Mission;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Squads;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Squads;
using Bulwark.Tests.Sim.Swarm;
using Bulwark.Tests.Sim.Td;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F5.3: Forward Hive, Rescue Stranded Squad, Data Cache, No-Leak, rewards and payout (pure).</summary>
#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
[TestSuite]
public class ObjectiveSimTest
{
    private const float Dt = 1f / 30f;

    private static readonly Vector3 Fob = new(0, 0, -45);
    private static readonly Vector3 North = new(0, 0, 40), West = new(-40, 0, 40);
    private static readonly Vector3 HivePos = new(-30, 0, 25), RescuePos = new(-15, 0, 35), CachePos = new(10, 0, 25);

    private sealed class FakeMech : IMechInputSink, IDownable
    {
        public Vector3 At;
        public bool IsDowned { get; set; }
        public void SetIntent(in MechIntent intent) { }
        public MechMovementStats Stats => MechMovementStats.Default;
        public Vector3 WorldPosition => At;
    }

    private static readonly EnemyStats Spitterish = EnemySimTest.Skitter with { Id = "enemy.spitter" };

    private sealed class Rig
    {
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly AggroTargets Targets = new();
        public readonly EnemySim Enemies;
        public readonly TeamPoints Points;
        public readonly FobSim FobSim;
        public readonly SquadSim Squads;
        public readonly FlowFieldService Flow;
        public readonly MechRegistry Mechs = new();
        public readonly FakeMech Mech = new() { At = Fob + new Vector3(0, 0, 30) };
        public readonly ObjectiveSim Sim;
        public readonly WaveSpawner Spawner;
        public readonly ProjectilePool Pool = new(512);
        public readonly ProjectileSystem Projectiles;
        public readonly List<ObjectiveCompleted> Completed = new();
        public readonly List<ObjectiveFailed> Failed = new();

        public Rig()
        {
            var hf = BuildGridTest.Terrain();
            World.SetMap(hf, null);
            World.SetObjectives(Fob, 6f, new[] { North, West }, new[] { "north", "west" }, null);
            Vector3 OnGround(Vector3 p) => p with { Y = hf.Sample(p.X, p.Z) }; // markers sit on the terrain, as on real maps
            World.SetObjectiveMarkers(new Dictionary<string, Vector3> { ["hive"] = OnGround(HivePos), ["rescue"] = OnGround(RescuePos), ["cache"] = OnGround(CachePos) });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter, Spitterish });
            Enemies = new EnemySim(types, World, Events) { Targets = Targets };
            Points = new TeamPoints(Events, types, EconomyRules.Default);
            Flow = new FlowFieldService(World);
            Flow.SetMap(new CostField(FlowGrid.Over(hf)), Fob.X, Fob.Z, 6f);
            Flow.WaitForPending();
            Flow.SimTick(0, Dt);
            FobSim = new FobSim(World, Events, FobStats.Default with { TurretRange = 0.01f }) { Targets = Targets, Enemies = Enemies, Pool = Pool };
            FobSim.SimTick(0, Dt);
            Mechs.Register(7, Mech);
            Squads = new SquadSim(World, Events, new SquadTable(new[] { SquadSimTest.Rifle }), 6)
            {
                Targets = Targets, Enemies = Enemies, Pool = Pool, Points = Points, Flow = Flow, Fob = FobSim,
                MechPosition = peer => peer == 7 ? Mech.At : null,
            };
            Sim = new ObjectiveSim(Enemies, World, Events) { Squads = Squads, Points = Points, Fob = FobSim, Mechs = Mechs };
            Spawner = new WaveSpawner(Enemies, World, types);
            Projectiles = new ProjectileSystem(Pool, World, Events, collideWithStatics: false)
            {
                Combat = new CombatTargets { Enemies = Enemies, Structures = Sim },
            };
            Events.Subscribe((in ObjectiveCompleted e) => Completed.Add(e));
            Events.Subscribe((in ObjectiveFailed e) => Failed.Add(e));
        }

        public void Load(params ObjectiveStats[] objectives)
        {
            Sim.Load(objectives);
            Sim.Running = true;
        }

        public void Run(float seconds, bool enemies = false)
        {
            int n = (int)MathF.Round(seconds / Dt);
            for (int i = 0; i < n; i++)
            {
                Flow.SimTick(0, Dt);
                if (enemies) Enemies.Step(Dt);
                Squads.Step(Dt);
                Sim.SimTick(i, Dt);
                Spawner.SimTick(i, Dt);
                Projectiles.Step(Dt);
            }
        }
    }

    private static ObjectiveStats Hive(int start = 10, int batch = 10, int cap = 50) => new()
    {
        Kind = ObjectiveKind.Hive, DisplayName = "Hive", MarkerId = "hive", RewardPoints = 400, RewardCredits = 400,
        SpawnPointId = "west", GuardsStart = start, GuardBatch = batch, GuardCap = cap, GuardInterval = 20f, HiveHp = 6000f,
    };

    private static ObjectiveStats Rescue() => new()
    {
        Kind = ObjectiveKind.Rescue, DisplayName = "Rescue", MarkerId = "rescue", RewardPoints = 300, RewardCredits = 300,
    };

    private static ObjectiveStats Cache() => new()
    {
        Kind = ObjectiveKind.Cache, DisplayName = "Cache", MarkerId = "cache", RewardPoints = 200, RewardCredits = 600,
        SecretUnlockId = "secret.test", CacheSeconds = 45f,
    };

    private static ObjectiveStats NoLeak() => new() { Kind = ObjectiveKind.NoLeak, DisplayName = "No Leaks", RewardCredits = 800 };

    // ---------------------------------------------------------------- hive

    [TestCase]
    public void HiveGuardsStartReinforceAndRespectTheCap()
    {
        var rig = new Rig();
        rig.Load(Hive(start: 10, batch: 10, cap: 25));
        AssertThat(rig.Enemies.GuardCount).IsEqual(10);
        AssertThat(rig.Enemies.WaveCount).IsEqual(0); // guards don't hold a wave open
        rig.Run(20.05f);
        AssertThat(rig.Enemies.GuardCount).IsEqual(20);
        rig.Run(20.05f);
        AssertThat(rig.Enemies.GuardCount).IsEqual(25); // capped
        rig.Run(20.05f);
        AssertThat(rig.Enemies.GuardCount).IsEqual(25);
    }

    [TestCase]
    public void GuardsHoldNearTheirHive()
    {
        var rig = new Rig();
        rig.Load(Hive());
        rig.Run(10f, enemies: true);
        for (int i = 0; i < rig.Enemies.Count; i++)
        {
            var p = rig.Enemies.Position[rig.Enemies.ActiveSlot(i)];
            AssertThat(new Vector2(p.X - HivePos.X, p.Z - HivePos.Z).Length()).IsLess(EnemySim.GuardPostRadius + 8f);
        }
    }

    [TestCase]
    public void DestroyingTheHiveRemovesItsSpawnPointAndReleasesGuards()
    {
        var rig = new Rig();
        rig.Load(Hive());
        long before = rig.Points.Balance;
        rig.Sim.DamageHive(0, 5999f, 7);
        AssertThat(rig.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Active);
        rig.Sim.DamageHive(0, 10f, 7);
        AssertThat(rig.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Complete);
        AssertThat(rig.Completed.Single().Owner).IsEqual(7);
        AssertThat(rig.Points.Balance - before).IsEqual(400L);
        AssertThat(rig.World.SpawnPointEnabled[1]).IsFalse();
        AssertThat(rig.Enemies.GuardCount).IsEqual(0);
        AssertThat(rig.Enemies.WaveCount).IsEqual(10); // the released guards now count
        AssertThat(rig.Sim.Count).IsEqual(0); // no longer lockable

        // A group pointed at the removed point spawns from the remaining one instead.
        rig.Enemies.Clear();
        rig.Spawner.Begin(new WaveStats { Groups = new[] { new SpawnGroupStats { EnemyId = "enemy.skitter", Count = 10, SpawnPoint = "west" } } });
        rig.Run(0.2f);
        AssertThat(rig.Enemies.Count).IsEqual(10);
        for (int i = 0; i < rig.Enemies.Count; i++)
            AssertThat(rig.Enemies.Position[rig.Enemies.ActiveSlot(i)].DistanceTo(North with { Y = rig.Enemies.Position[rig.Enemies.ActiveSlot(i)].Y })).IsLess(8.1f);

        rig.Sim.Reset();
        AssertThat(rig.World.SpawnPointEnabled[1]).IsTrue();
    }

    [TestCase]
    public void ProjectilesAndSplashDamageTheHive()
    {
        var rig = new Rig();
        rig.Load(Hive(start: 0));
        AssertThat(rig.Sim.Count).IsEqual(1);
        AssertThat(rig.Sim.TryGetById(ObjectiveSim.TargetIdBase, out var lockC)).IsTrue();
        var centre = lockC.Position;
        var from = centre + new Vector3(0, 30, 0); // from above: the test terrain slopes up behind it
        rig.Pool.Spawn(new ProjectileSpawn { Position = from, Velocity = (centre - from).Normalized() * 300f, Lifetime = 2f, Damage = 100f, OwnerId = 7 });
        rig.Run(0.5f);
        AssertThat(rig.Sim.Objectives[0].Hp).IsEqualApprox(5900f, 0.5f);
        AssertThat(rig.Projectiles.StructureHits).IsEqual(1L);
        // A splash round bursting next to it (on the ground beside) also damages it.
        var beside = rig.Sim.Objectives[0].Position + new Vector3(7f, 0.5f, 0f);
        rig.Pool.Spawn(new ProjectileSpawn { Position = beside + new Vector3(0, 6, 0), Velocity = Vector3.Down * 100f, Lifetime = 1f, Damage = 300f, SplashRadius = 5f, OwnerId = 7 });
        rig.Run(0.5f);
        AssertThat(rig.Sim.Objectives[0].Hp).IsLess(5900f);
    }

    // ---------------------------------------------------------------- rescue

    [TestCase]
    public void RescueSquadFollowsTheFirstMechAndJoinsItAtTheFob()
    {
        var rig = new Rig();
        for (int i = 0; i < 6; i++) { rig.Points.Award(1000, PointsReason.Debug, 7); }
        rig.Load(Rescue());
        var o = rig.Sim.Objectives[0];
        var sq = rig.Squads.Get(o.SquadId)!;
        AssertThat(sq.Free).IsTrue();
        AssertThat(sq.Owner).IsEqual(0);
        rig.Run(3f);
        AssertThat(o.Rescuer).IsEqual(0);
        AssertThat(sq.Anchor.DistanceTo(RescuePos with { Y = sq.Anchor.Y })).IsLess(3f);

        // Free squads don't use up the cap: six bought squads still fit.
        for (int i = 0; i < 6; i++) AssertThat(rig.Squads.Buy(0, 7)).IsNotNull();

        rig.Mech.At = RescuePos + new Vector3(8, 0, 0);
        rig.Run(0.2f);
        AssertThat(o.Rescuer).IsEqual(7);
        AssertThat(sq.Order).IsEqual(SquadOrderKind.Follow);
        // Walk the mech home; the squad follows.
        for (int step = 0; step < 40 && o.Status == ObjectiveStatus.Active; step++)
        {
            var to = Fob + new Vector3(0, 0, 14);
            var d = to - rig.Mech.At;
            if (d.Length() > 3f) rig.Mech.At += d.Normalized() * 3f;
            rig.Run(1f);
        }
        AssertThat(o.Status).IsEqual(ObjectiveStatus.Complete);
        AssertThat(sq.Owner).IsEqual(7);
        AssertThat(rig.Completed.Single().Owner).IsEqual(7);
    }

    [TestCase]
    public void RescueFailsWhenTheSquadIsWiped()
    {
        var rig = new Rig();
        rig.Load(Rescue());
        var sq = rig.Squads.Get(rig.Sim.Objectives[0].SquadId)!;
        foreach (int m in sq.Members.ToArray()) rig.Squads.Damage(m, 10_000f, 0f, Vector3.Forward);
        rig.Run(0.2f);
        AssertThat(rig.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Failed);
        AssertThat(rig.Failed.Single().Kind).IsEqual(ObjectiveKind.Rescue);
    }

    // ---------------------------------------------------------------- cache

    [TestCase]
    public void CacheUploadsOnlyWithAMechInsideAndAmbushesOnce()
    {
        var rig = new Rig();
        rig.Load(Cache());
        var o = rig.Sim.Objectives[0];
        rig.Run(5f);
        AssertThat(o.Progress).IsEqual(0f);
        AssertThat(rig.Enemies.Count).IsEqual(0);

        rig.Mech.At = CachePos + new Vector3(5, 0, 0);
        rig.Run(9f); // 20 %
        AssertThat(o.Progress).IsEqualApprox(0.2f, 0.01f);
        AssertThat(rig.Enemies.Count).IsEqual(36); // 30 + 6 in a ring
        for (int i = 0; i < rig.Enemies.Count; i++)
        {
            var p = rig.Enemies.Position[rig.Enemies.ActiveSlot(i)];
            float d = new Vector2(p.X - CachePos.X, p.Z - CachePos.Z).Length();
            AssertThat(d).IsBetween(34.9f, 45.1f);
        }

        rig.Mech.At = CachePos + new Vector3(30, 0, 0); // left: pauses, doesn't reset
        rig.Run(5f);
        AssertThat(o.Progress).IsEqualApprox(0.2f, 0.01f);
        rig.Mech.IsDowned = false;
        rig.Mech.At = CachePos;
        rig.Run(36.2f);
        AssertThat(o.Status).IsEqual(ObjectiveStatus.Complete);
        AssertThat(rig.Enemies.Count).IsEqual(36); // ambush only once
    }

    [TestCase]
    public void ADownedMechDoesntUpload()
    {
        var rig = new Rig();
        rig.Load(Cache());
        rig.Mech.At = CachePos;
        rig.Mech.IsDowned = true;
        rig.Run(3f);
        AssertThat(rig.Sim.Objectives[0].Progress).IsEqual(0f);
    }

    // ---------------------------------------------------------------- no-leak + payout

    [TestCase]
    public void NoLeakFailsOnFobDamageOrCompletesOnVictory()
    {
        var rig = new Rig();
        rig.Load(NoLeak());
        rig.Sim.OnVictory();
        AssertThat(rig.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Complete);

        var rig2 = new Rig();
        rig2.Load(NoLeak());
        rig2.Events.Publish(new FobDamaged(10f, Fob, Vector3.Forward, 19990f));
        AssertThat(rig2.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Failed);
        rig2.Sim.OnVictory();
        AssertThat(rig2.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Failed);

        var rig3 = new Rig();
        rig3.Load(NoLeak());
        rig3.Sim.Running = false; // not being played (briefing / after the end): ignored
        rig3.Events.Publish(new FobDamaged(10f, Fob, Vector3.Forward, 19990f));
        AssertThat(rig3.Sim.Objectives[0].Status).IsEqual(ObjectiveStatus.Active);
    }

    [TestCase]
    public void PayoutAddsCompletedObjectiveCreditsOnVictoryOnly()
    {
        var rig = new Rig();
        rig.Load(Hive(start: 0), Cache(), NoLeak());
        rig.Sim.DamageHive(0, 10_000f, 7);
        rig.Sim.OnVictory();
        var mission = new MissionStats { BasePayout = 1000, PerWavePayout = 300, CreditsPerKillPoint = 1f, FobBonusFraction = 0.5f, DefeatFraction = 0.5f };
        var win = MissionPayout.Compute(mission, true, 3, 0, 1f, rig.Sim.Objectives);
        AssertThat(win.Count(l => l.Label.StartsWith("Bonus:"))).IsEqual(2); // hive + no-leak; cache incomplete
        AssertThat(win.Where(l => l.Label.StartsWith("Bonus:")).Sum(l => l.Credits)).IsEqual(1200);
        var lose = MissionPayout.Compute(mission, false, 1, 0, 0f, rig.Sim.Objectives);
        AssertThat(lose.Any(l => l.Label.StartsWith("Bonus:"))).IsFalse();
    }

    [TestCase]
    public void CheckRefsCoversObjectiveMarkersSpawnPointsAndSquads()
    {
        var m = new MissionStats
        {
            Objectives = new[]
            {
                Hive(),
                new ObjectiveStats { Kind = ObjectiveKind.Hive, DisplayName = "Bad hive", MarkerId = "nowhere", SpawnPointId = "south", GuardEnemyId = "enemy.nope" },
                new ObjectiveStats { Kind = ObjectiveKind.Rescue, DisplayName = "Bad rescue", MarkerId = "rescue", SquadId = "squad.nope" },
            },
        };
        var p = m.CheckRefs(id => id == "enemy.skitter", new[] { "north", "west" }, mk => mk is "hive" or "rescue" or "cache", sq => sq == "squad.rifle_team");
        var all = string.Join(" ", p);
        AssertThat(p.Count).IsEqual(4);
        AssertThat(all).Contains("nowhere").Contains("south").Contains("enemy.nope").Contains("squad.nope");
    }
}
#pragma warning restore GdUnit0501
