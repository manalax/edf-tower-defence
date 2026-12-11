namespace Bulwark.Tests.Sim.Projectiles;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.7: the enemy projectile pool, arc aim, collisions, damage to mechs (pure).</summary>
[TestSuite]
public class EnemyProjectilesTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private const float Dt = 1f / 30f;

    internal static readonly EnemyStats Spitter = EnemySimTest.Skitter with
    {
        Id = "enemy.spitter", MaxHp = 40f, MaxSpeed = 6f, AggroRadius = 60f, MeleeDamage = 0f, AttackKind = AttackKind.Ranged,
        FireRange = 35f, FireInterval = 2.5f, FireWindup = 0.3f, ProjectileSpeed = 40f, ProjectileGravity = 20f,
        ProjectileDamage = 150f, ProjectileDamageType = DamageType.Energy, ProjectileSplash = 1.5f, ProjectileImpulse = 2f,
        AimSpread = 0f, ProjectileLifetime = 4f, AttackClipSeconds = 0.5f, CorpseHp = 60f,
    };

    internal sealed class Rig
    {
        public readonly SimWorld World = new();
        public readonly EventBus Events = new();
        public readonly AggroTargets Targets = new();
        public readonly EnemySim Enemies;
        public readonly CorpseSim Corpses;
        public readonly EnemyProjectiles Globs;
        public readonly List<EnemyProjectileImpact> Impacts = new(4096);

        public Rig(bool flat = true, EnemyStats? spitter = null)
        {
            World.SetMap(flat ? Flat() : EnemySimTest.Slope(), null);
            World.SetObjectives(new Vector3(0, 0, 90), 14f, null);
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter, spitter ?? Spitter });
            Enemies = new EnemySim(types, World, Events) { Targets = Targets };
            Corpses = new CorpseSim(types, World, Events) { Enemies = Enemies };
            Globs = new EnemyProjectiles(World, Events) { Targets = Targets, Enemies = Enemies, Corpses = Corpses };
            Enemies.ProjectileSpawner = Globs;
            Events.Subscribe((in EnemyProjectileImpact e) => Impacts.Add(e));
        }

        public byte SpitterType => Enemies.Types.TypeIdOf("enemy.spitter");

        public void Tick()
        {
            Enemies.Step(Dt);
            Corpses.Step(Dt);
            Globs.Step(Dt);
        }

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) Tick();
        }

        public void Fly(int maxTicks = 200)
        {
            for (int i = 0; i < maxTicks && Globs.Count > 0; i++) Globs.Step(Dt);
        }
    }

    internal static HeightField Flat()
    {
        var h = new float[201 * 201];
        return new HeightField(-100, -100, 1, 201, 201, h);
    }

    private static EnemyProjectileSpawn Shot(Vector3 from, Vector3 velocity, float damage = 150f) => new()
    {
        Position = from, Velocity = velocity, Gravity = 20f, Lifetime = 4f, Damage = damage, DamageType = DamageType.Energy,
        Splash = 1.5f, Impulse = 2f,
    };

    [TestCase]
    public void PoolCapacityAndDrops()
    {
        var rig = new Rig();
        var pool = new EnemyProjectiles(rig.World, null, capacity: 4);
        for (int i = 0; i < 6; i++) pool.Launch(Shot(new Vector3(0, 50, 0), new Vector3(0, 0, -1)));
        AssertThat(pool.Count).IsEqual(4);
        AssertThat(pool.Dropped).IsEqual(2L);
    }

    [TestCase]
    public void ArcSolveLandsOnAStationaryPoint()
    {
        var from = new Vector3(0, 1.35f, 0);
        var to = new Vector3(20, 1.8f, -28); // ~34 m
        var v = Ballistics.SolveArc(from, to, 40f, 20f);
        AssertThat(v.Length()).IsEqualApprox(40f, 1e-3f);
        AssertThat(v.Y).IsGreater(0f); // an arc
        // Integrate exactly like the pool does and find the closest approach.
        // Fly it through the pool (exact parabola per step) and take the closest approach along each segment.
        var rig = new Rig();
        rig.Globs.Launch(Shot(from, v) with { Lifetime = 3f });
        float best = float.MaxValue;
        for (int i = 0; i < 90 && rig.Globs.Count > 0; i++)
        {
            int s = rig.Globs.ActiveSlot(0);
            rig.Globs.Step(Dt);
            if (!(rig.Globs.Count > 0)) break;
            var a = rig.Globs.PrevPosition[s];
            var b = rig.Globs.Position[s];
            var ab = b - a;
            float t = Math.Clamp((to - a).Dot(ab) / ab.Dot(ab), 0f, 1f);
            best = MathF.Min(best, (a + ab * t).DistanceTo(to));
        }
        AssertThat(best).IsLess(0.05f);
    }

    [TestCase]
    public void SpittersLeadAMovingTarget()
    {
        var rig = new Rig();
        var target = new AggroTest.FakeTarget { FeetPosition = new Vector3(0, 0, -30), Velocity = new Vector3(6, 0, 0) };
        rig.Targets.Add(target);
        rig.Enemies.Spawn(rig.SpitterType, new Vector3(0, 0, 0));
        var launched = new List<EnemyProjectileLaunched>();
        rig.Events.Subscribe((in EnemyProjectileLaunched e) => launched.Add(e));
        float closest = float.MaxValue;
        for (int t = 0; t < 120 && launched.Count == 0; t++)
        {
            target.FeetPosition += target.Velocity * Dt;
            rig.Tick();
        }
        AssertThat(launched.Count).IsEqual(1);
        AssertThat(launched[0].Velocity.X).IsGreater(1f); // aimed ahead (+X), not at the current position
        for (int t = 0; t < 120 && rig.Globs.Count > 0; t++)
        {
            target.FeetPosition += target.Velocity * Dt;
            for (int i = 0; i < rig.Globs.Count; i++)
                closest = MathF.Min(closest, rig.Globs.Position[rig.Globs.ActiveSlot(i)].DistanceTo(target.FeetPosition + new Vector3(0, 1.8f, 0)));
            rig.Globs.Step(Dt);
        }
        AssertThat(target.Hits).IsGreaterEqual(1); // led shot connects with the moving target
    }

    [TestCase]
    public void DirectHitAndSplashOnMechs()
    {
        var rig = new Rig();
        var a = new AggroTest.FakeTarget { TargetId = 1, FeetPosition = new Vector3(0, 0, -20) };
        var b = new AggroTest.FakeTarget { TargetId = 2, FeetPosition = new Vector3(2.0f, 0, -17.6f) }; // beside the path, skin 0.55 m from the impact
        rig.Targets.Add(a);
        rig.Targets.Add(b);
        rig.Globs.Launch(Shot(new Vector3(0, 2f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f });
        rig.Fly();
        float direct = 150f * 1000f / 1300f; // energy armour 300
        AssertThat(a.Hits).IsEqual(1);
        AssertThat(a.Damage).IsEqualApprox(direct, 1e-3f);
        AssertThat(b.Hits).IsEqual(1); // splash reached its skin
        AssertThat(b.Damage).IsLess(direct);
        AssertThat(b.Damage).IsGreater(direct * 0.25f);
        AssertThat(rig.Impacts[0].Surface).IsEqual(EnemyImpactSurface.Mech);
    }

    [TestCase]
    public void TerrainAndPropTops()
    {
        var rig = new Rig();
        // Terrain: a shot into the ground.
        rig.Globs.Launch(Shot(new Vector3(0, 3f, 0), new Vector3(0, -10, -10)));
        rig.Fly();
        AssertThat(rig.Impacts[^1].Surface).IsEqual(EnemyImpactSurface.Terrain);

        // A 4 m tall prop at z = −20: a low flat shot hits it, a high one passes over.
        var cost = new CostField(new FlowGrid(-100, -100, 2, 100, 100));
        cost.RasterizeBox(new Transform3D(Basis.Identity, new Vector3(0, 2, -20)), new Vector3(10, 4, 2), 0.8f);
        rig.World.SetFlowField(Bulwark.Tests.Sim.Flow.FlowTestUtil.Solve(cost, 0, 90, 14f));
        rig.World.Flow!.StaticTop = cost.StaticTop;
        rig.Globs.Launch(Shot(new Vector3(0, 2f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f });
        rig.Fly();
        AssertThat(rig.Impacts[^1].Surface).IsEqual(EnemyImpactSurface.Static);
        AssertThat(rig.Impacts[^1].Position.Z).IsGreater(-22f);
        rig.Globs.Launch(Shot(new Vector3(0, 6f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f, Lifetime = 1.2f });
        int before = rig.Impacts.Count;
        rig.Fly();
        AssertThat(rig.Impacts.Count).IsEqual(before); // flew over the 4 m top and expired
    }

    [TestCase]
    public void LowShotsHitCorpsesAndEnemiesButHighOnesDoNot()
    {
        var rig = new Rig();
        int c = rig.Corpses.Spawn(0, new Vector3(0, 0, -15), Vector3.Zero, 0f);
        rig.Corpses.Step(Dt);
        rig.Globs.Launch(Shot(new Vector3(0, 0.3f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f, Damage = 30f });
        rig.Fly();
        AssertThat(rig.Impacts[^1].Surface).IsEqual(EnemyImpactSurface.Corpse);
        AssertThat(rig.Corpses.Velocity[c].Z).IsLess(-0.5f); // knocked

        ushort e = rig.Enemies.Spawn(0, new Vector3(10, 0, -15));
        rig.Enemies.Step(Dt);
        float hp = rig.Enemies.Hp[rig.Enemies.SlotOf(e)];
        rig.Globs.Launch(Shot(new Vector3(10, 0.9f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f });
        rig.Fly();
        AssertThat(rig.Impacts[^1].Surface).IsEqual(EnemyImpactSurface.Enemy);
        AssertThat(rig.Enemies.Hp[rig.Enemies.SlotOf(e)]).IsEqual(hp); // blocked, not hurt

        rig.Globs.Launch(Shot(new Vector3(10, 6f, 0), new Vector3(0, 0, -40)) with { Gravity = 0f, Lifetime = 1f });
        int before = rig.Impacts.Count;
        rig.Fly();
        AssertThat(rig.Impacts.Count).IsEqual(before); // high: ignores the bodies below
    }

    [TestCase]
    public void SpitterStopsAtRangeAndFiresOnSchedule()
    {
        var rig = new Rig();
        var target = new AggroTest.FakeTarget { FeetPosition = new Vector3(0, 0, -55) };
        rig.Targets.Add(target);
        ushort id = rig.Enemies.Spawn(rig.SpitterType, new Vector3(0, 0, 0));
        int shots = 0;
        long firstShot = -1, lastShot = -1;
        rig.Events.Subscribe((in EnemyProjectileLaunched _) => shots++);
        for (int t = 0; t < 30 * 12; t++)
        {
            int before = shots;
            rig.Tick();
            if (shots > before) { if (firstShot < 0) firstShot = t; lastShot = t; }
        }
        var p = rig.Enemies.Position[rig.Enemies.SlotOf(id)];
        float d = new Vector2(p.X, p.Z + 55).Length();
        AssertThat(d).IsBetween(30f, 35.5f);                       // stopped at range, didn't close to melee
        AssertThat(rig.Enemies.State[rig.Enemies.SlotOf(id)]).IsEqual(EnemyState.Attacking);
        AssertThat(shots).IsGreaterEqual(3);
        float interval = (lastShot - firstShot) / (float)(shots - 1) / 30f;
        AssertThat(interval).IsEqualApprox(2.5f, 1.5f / 30f);
        AssertThat(target.Hits).IsGreaterEqual(shots - 1);         // stationary target, no spread: hits

        target.FeetPosition = new Vector3(0, 0, -150);              // beyond 90 m leash
        rig.Tick();
        AssertThat(rig.Enemies.State[rig.Enemies.SlotOf(id)]).IsEqual(EnemyState.Advancing);
    }

    [TestCase]
    public void ThreadedDetectionMatchesSingleThreaded()
    {
        (Vector3[] Positions, int Impacts) Run(bool threaded)
        {
            var rig = new Rig(flat: false);
            using var pool = new WorkerPool(3);
            if (threaded) rig.Globs.Workers = pool;
            rig.Targets.Add(new AggroTest.FakeTarget { FeetPosition = new Vector3(5, 0, -20) });
            rig.Enemies.SpawnBurst(0, new Vector3(0, 0, -40), 300, 15f);
            var rng = new Random(9);
            for (int t = 0; t < 60; t++)
            {
                for (int i = 0; i < 150; i++)
                    rig.Globs.Launch(Shot(new Vector3((float)rng.NextDouble() * 80 - 40, 1f + (float)rng.NextDouble() * 20, (float)rng.NextDouble() * 80 - 60),
                        new Vector3((float)rng.NextDouble() * 30 - 15, (float)rng.NextDouble() * 10, (float)rng.NextDouble() * 30 - 15)));
                rig.Tick();
            }
            var pos = new Vector3[rig.Globs.Count];
            for (int i = 0; i < pos.Length; i++) pos[i] = rig.Globs.Position[rig.Globs.ActiveSlot(i)];
            return (pos, rig.Impacts.Count);
        }
        var a = Run(false);
        var b = Run(true);
        AssertThat(b.Impacts).IsEqual(a.Impacts);
        AssertThat(b.Positions.Length).IsEqual(a.Positions.Length);
        for (int i = 0; i < a.Positions.Length; i++) AssertThat(b.Positions[i]).IsEqual(a.Positions[i]);
        AssertThat(a.Impacts).IsGreater(100);
    }

    [TestCase]
    public void TenThousandLiveDoNotAllocate()
    {
        var rig = new Rig();
        rig.Targets.Add(new AggroTest.FakeTarget { FeetPosition = new Vector3(0, 0, 0) });
        var rng = new Random(2);
        for (int i = 0; i < EnemyProjectiles.DefaultCapacity; i++)
            rig.Globs.Launch(Shot(new Vector3((float)rng.NextDouble() * 160 - 80, 40f + (float)rng.NextDouble() * 40, (float)rng.NextDouble() * 160 - 80),
                new Vector3((float)rng.NextDouble() * 20 - 10, 15f, (float)rng.NextDouble() * 20 - 10)));
        rig.Globs.Step(Dt);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) rig.Globs.Step(Dt);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(rig.Globs.Count).IsEqual(EnemyProjectiles.DefaultCapacity);
    }
#pragma warning restore GdUnit0501
}
