namespace Bulwark.Tests.Sim.Td;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Projectiles;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F3.1: FOB HP and destruction, the built-in turret, enemies attacking the FOB (pure).</summary>
[TestSuite]
public class FobSimTest
{
    private const float Dt = 1f / 30f;

    internal sealed class Rig
    {
        public readonly SimWorld World = new();
        public readonly EventBus Events = new();
        public readonly AggroTargets Targets = new();
        public readonly EnemySim Enemies;
        public readonly CorpseSim Corpses;
        public readonly ProjectilePool Pool = new(1024);
        public readonly ProjectileSystem Projectiles;
        public readonly EnemyProjectiles Globs;
        public readonly FobSim Fob;
        public readonly List<EnemyKilled> Kills = new();
        public readonly List<FobDestroyed> Destroyed = new();
        public readonly Vector3 Goal;

        public Rig(FobStats? stats = null)
        {
            World.SetMap(EnemySimTest.Slope(), null);
            Goal = new Vector3(0, World.HeightField!.Sample(0, 60), 60);
            World.SetObjectives(Goal, 14f, new[] { new Vector3(0, 0, -80) });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter, EnemyProjectilesTest.Spitter });
            Enemies = new EnemySim(types, World, Events) { Targets = Targets };
            Corpses = new CorpseSim(types, World, Events) { Enemies = Enemies };
            Enemies.Piles = Corpses;
            Projectiles = new ProjectileSystem(Pool, World, Events, collideWithStatics: false)
            {
                Combat = new CombatTargets { Enemies = Enemies, Corpses = Corpses, Aggro = Targets },
            };
            Globs = new EnemyProjectiles(World, Events) { Targets = Targets, Enemies = Enemies, Corpses = Corpses };
            Enemies.ProjectileSpawner = Globs;
            Fob = new FobSim(World, Events, stats ?? FobStats.Default) { Targets = Targets, Enemies = Enemies, Pool = Pool };
            Events.Subscribe((in EnemyKilled e) => Kills.Add(e));
            Events.Subscribe((in FobDestroyed e) => Destroyed.Add(e));
        }

        public void Tick()
        {
            Enemies.Step(Dt);
            Corpses.Step(Dt);
            Fob.SimTick(0, Dt);
            Projectiles.Step(Dt);
            Globs.SimTick(0, Dt);
        }

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) Tick();
        }

        public float Ground(float x, float z) => World.HeightField!.Sample(x, z);
    }

    private static FobStats NoTurret => FobStats.Default with { TurretRange = 0.01f };

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void FobRegistersTakesDamageAndFallsOnce()
    {
        var rig = new Rig(NoTurret);
        rig.Tick();
        AssertThat(rig.Fob.Active).IsTrue();
        AssertThat(rig.Targets.ById(FobSim.FobTargetId)).IsNotNull();
        AssertThat(rig.Targets.ById(FobSim.TurretTargetId)).IsNotNull();
        var fob = rig.Fob.Fob;
        fob.ApplyDamage(new DamageResult(5000f, 0f), rig.Goal, Vector3.Forward, 3);
        AssertThat(rig.Fob.Hp).IsEqual(15000f);
        AssertThat(rig.Fob.SecondsSinceDamaged).IsEqual(0.0);
        fob.ApplyDamage(new DamageResult(20000f, 0f), rig.Goal, Vector3.Forward, 3);
        fob.ApplyDamage(new DamageResult(100f, 0f), rig.Goal, Vector3.Forward, 3);
        AssertThat(rig.Fob.Hp).IsEqual(0f);
        AssertThat(rig.Destroyed.Count).IsEqual(1);
        AssertThat(rig.Targets.ById(FobSim.FobTargetId)).IsNull();
        AssertThat(fob.IsAlive).IsFalse();
        rig.Fob.Reset();
        AssertThat(rig.Fob.Hp).IsEqual(20000f);
        AssertThat(rig.Targets.ById(FobSim.FobTargetId)).IsNotNull();
    }

    [TestCase]
    public void TurretShootsTheEnemyClosestToTheFob()
    {
        var rig = new Rig();
        rig.Tick();
        // Both in range of the turret; the nearer one to the FOB is picked first.
        ushort near = rig.Enemies.Spawn(0, new Vector3(0, 0, rig.Goal.Z - 25));
        ushort far = rig.Enemies.Spawn(0, new Vector3(20, 0, rig.Goal.Z - 38));
        rig.Ticks(2);
        AssertThat(rig.Fob.TurretTargetNetId).IsEqual((int)near);
        rig.Ticks(150);
        AssertThat(rig.Kills.Count).IsGreaterEqual(1);
        AssertThat(rig.Kills[0].NetId).IsEqual(near);
        AssertThat(rig.Kills[0].KillerId).IsEqual(FobSim.OwnerId);
    }

    [TestCase]
    public void TurretFiresAtItsRateAndStopsWhenDestroyed()
    {
        var rig = new Rig();
        rig.Tick();
        for (int i = 0; i < 40; i++) rig.Enemies.Spawn(0, new Vector3(-20 + i, 0, rig.Goal.Z - 35));
        rig.Ticks(30); // slew on
        long before = rig.Fob.TurretShots;
        rig.Ticks(90); // 3 s
        AssertThat(rig.Fob.TurretShots - before).IsBetween(10L, 13L); // 4 / s
        rig.Fob.Turret.ApplyDamage(new DamageResult(3000f, 0f), rig.Fob.TurretPosition, Vector3.Down, 0);
        AssertThat(rig.Fob.TurretDestroyed).IsTrue();
        AssertThat(rig.Targets.ById(FobSim.TurretTargetId)).IsNull();
        long shots = rig.Fob.TurretShots;
        rig.Ticks(60);
        AssertThat(rig.Fob.TurretShots).IsEqual(shots);
    }

    [TestCase]
    public void SkittersBiteTheBunkerFromOutside()
    {
        var rig = new Rig(NoTurret);
        rig.Tick();
        for (int i = 0; i < 20; i++) rig.Enemies.Spawn(0, new Vector3(-10 + i, 0, rig.Goal.Z - 30));
        rig.Ticks(10 * 30); // 20 biters would bring 20,000 HP down in ~12 s
        AssertThat(rig.Fob.Destroyed).IsFalse();
        AssertThat(rig.Enemies.AtGoalCount).IsEqual(0);
        AssertThat(rig.Enemies.AttackingCount).IsGreater(8);
        AssertThat(rig.Fob.Hp).IsLess(20000f - 3000f);
        for (int k = 0; k < rig.Enemies.Count; k++)
        {
            int s = rig.Enemies.ActiveSlot(k);
            AssertThat(AggroGeometry.CoreDistance(rig.Goal, rig.Fob.Stats.HalfExtents, rig.Enemies.Position[s])).IsGreater(0.5f);
            AssertThat(rig.Enemies.TargetId[s]).IsNotEqual(FobSim.TurretTargetId);
        }
    }

    [TestCase]
    public void SpittersShellTheFobFromRange()
    {
        var rig = new Rig(NoTurret);
        rig.Tick();
        for (int i = 0; i < 8; i++) rig.Enemies.Spawn(1, new Vector3(-8 + 2 * i, 0, rig.Goal.Z - 60));
        rig.Ticks(15 * 30);
        AssertThat(rig.Fob.Hp).IsLess(20000f);
        AssertThat(rig.Globs.StructureHits).IsGreater(5L);
        for (int k = 0; k < rig.Enemies.Count; k++)
        {
            int s = rig.Enemies.ActiveSlot(k);
            float d = AggroGeometry.CoreDistance(rig.Goal, rig.Fob.Stats.HalfExtents, rig.Enemies.Position[s]);
            AssertThat(d).IsBetween(25f, 41f);
            AssertThat(rig.Enemies.TargetId[s]).IsNotEqual(FobSim.TurretTargetId);
        }
    }

    [TestCase]
    public void GlobSplashHurtsTheTurret()
    {
        var rig = new Rig(NoTurret);
        rig.Tick();
        var t = rig.Fob.TurretPosition;
        rig.Globs.Launch(new EnemyProjectileSpawn
        {
            Position = t + new Vector3(0, 6, 0), Velocity = Vector3.Down * 30f, Gravity = 0f, Lifetime = 2f,
            Damage = 150f, Splash = 1.5f, Owner = 0,
        });
        rig.Ticks(30);
        AssertThat(rig.Fob.TurretHp).IsLess(3000f);
    }

    [TestCase]
    public void DestroyedFobFailsTheMissionEvenWithLivePilots()
    {
        var rig = new Rig(NoTurret);
        var mechs = new Bulwark.Mech.MechRegistry();
        var watcher = new MissionFailWatcher(mechs, rig.Events) { Fob = rig.Fob };
        int fails = 0;
        string cause = "";
        rig.Events.Subscribe((in MissionFailed e) => { fails++; cause = e.Cause; });
        rig.Tick();
        rig.Fob.Fob.ApplyDamage(new DamageResult(1e6f, 0f), rig.Goal, Vector3.Forward, 0);
        int ticks = 0;
        while (watcher.State != MissionState.Failed && ticks < 300) { watcher.SimTick(ticks, Dt); ticks++; }
        AssertThat(fails).IsEqual(1);
        AssertThat(cause).IsEqual(MissionFailWatcher.FobDestroyedCause);
        AssertThat(ticks * Dt).IsEqualApprox(3f, 2 * Dt);
    }
#pragma warning restore GdUnit0501
}
