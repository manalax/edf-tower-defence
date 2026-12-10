namespace Bulwark.Tests.Sim.Projectiles;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.5: projectile flight and world collision (pure; synthetic terrain + fake static raycaster).</summary>
[TestSuite]
public class ProjectileSystemTest
{
    private const float Dt = 1f / 30f;

#pragma warning disable GdUnit0501 // Godot math structs only
    /// <summary>A flat plane at height <paramref name="h"/>, 101×101 vertices, spacing 1, origin (−50, −50).</summary>
    private static HeightField Flat(float h = 0f, Func<int, int, float>? shape = null)
    {
        var heights = new float[101 * 101];
        for (int j = 0; j < 101; j++)
            for (int i = 0; i < 101; i++)
                heights[j * 101 + i] = shape?.Invoke(i - 50, j - 50) ?? h;
        return new HeightField(-50, -50, 1, 101, 101, heights);
    }

    /// <summary>A vertical wall plane x = <see cref="X"/> (fake static prop).</summary>
    private sealed class WallAtX : IStaticRaycaster
    {
        public float X;
        public int Calls;

        public bool Raycast(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal)
        {
            Calls++;
            point = default;
            normal = default;
            if ((from.X - X) * (to.X - X) > 0f || from.X == to.X) return false;
            float t = (X - from.X) / (to.X - from.X);
            point = from + (to - from) * t;
            normal = new Vector3(Math.Sign(from.X - X), 0, 0);
            return true;
        }
    }

    private sealed class Rig
    {
        public readonly ProjectilePool Pool = new(2048);
        public readonly SimWorld World = new();
        public readonly EventBus Events = new();
        public readonly List<ProjectileImpact> Impacts = new();
        public readonly ProjectileSystem System;

        public Rig(HeightField? hf = null, IStaticRaycaster? statics = null)
        {
            World.SetMap(hf, statics);
            System = new ProjectileSystem(Pool, World, Events);
            Events.Subscribe((in ProjectileImpact e) => Impacts.Add(e));
        }

        public int Fire(Vector3 pos, Vector3 vel, float lifetime = 5f, float gravity = 0f) =>
            Pool.Spawn(new ProjectileSpawn { Position = pos, Velocity = vel, Lifetime = lifetime, GravityFactor = gravity, Damage = 1f });

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) System.Step(Dt);
        }
    }

    [TestCase]
    public void FliesStraightWithoutGravity()
    {
        var rig = new Rig();
        int s = rig.Fire(new Vector3(0, 10, 0), new Vector3(0, 0, -30));
        rig.Ticks(3);
        AssertThat(rig.Pool.Position[s].Z).IsEqualApprox(-3f, 1e-4f);
        AssertThat(rig.Pool.PrevPosition[s].Z).IsEqualApprox(-2f, 1e-4f);
        AssertThat(rig.Pool.Position[s].Y).IsEqual(10f);
    }

    [TestCase]
    public void GravityFactorBendsTheTrajectory()
    {
        var rig = new Rig();
        int s = rig.Fire(new Vector3(0, 100, 0), Vector3.Zero, gravity: 1f);
        rig.Ticks(30); // 1 s, semi-implicit Euler
        AssertThat(rig.Pool.Velocity[s].Y).IsEqualApprox(-ProjectileSystem.DefaultGravity, 1e-3f);
        AssertThat(rig.Pool.Position[s].Y).IsLess(100f - 4.5f);
    }

    [TestCase]
    public void FirstStepCoversOnlyTheRestOfTheTick()
    {
        var rig = new Rig();
        int s = rig.Pool.Spawn(new ProjectileSpawn { Position = Vector3.Zero, Velocity = new Vector3(0, 0, -300), Lifetime = 5f, FirstStep = Dt * 0.25f });
        rig.Ticks(1);
        AssertThat(rig.Pool.Position[s].Z).IsEqualApprox(-300f * Dt * 0.25f, 1e-4f);
        AssertThat(rig.Pool.PrevPosition[s] == Vector3.Zero).IsTrue(); // tracer starts at the muzzle
        rig.Ticks(1);
        AssertThat(rig.Pool.Position[s].Z).IsEqualApprox(-300f * Dt * 1.25f, 1e-3f);
    }

    [TestCase]
    public void ExpiresAfterLifetimeWithoutImpact()
    {
        var rig = new Rig();
        rig.Fire(new Vector3(0, 10, 0), new Vector3(0, 0, -10), lifetime: 0.5f);
        rig.Ticks(14);
        AssertThat(rig.Pool.Count).IsEqual(1);
        rig.Ticks(2);
        AssertThat(rig.Pool.Count).IsEqual(0);
        AssertThat(rig.Impacts.Count).IsEqual(0);
    }

    [TestCase]
    public void HitsTerrainAtTheRightPointWithNormal()
    {
        // Slope h = 0.5·x: a shot falling straight down at x = 10 must hit at y = 5.
        var rig = new Rig(Flat(shape: (i, j) => 0.5f * i));
        rig.Fire(new Vector3(10, 12, 3), new Vector3(0, -400, 0)); // 13.3 m per tick: reaches y = 5 in tick 1
        rig.Ticks(1);
        AssertThat(rig.Impacts.Count).IsEqual(1);
        var hit = rig.Impacts[0];
        AssertThat(hit.Surface).IsEqual(ImpactSurface.Terrain);
        AssertThat(hit.Position.Y).IsEqualApprox(5f, 0.05f);
        AssertThat(hit.Position.X).IsEqualApprox(10f, 1e-4f);
        var expectedNormal = new Vector3(-0.5f, 1f, 0f).Normalized();
        AssertThat(hit.Normal.DistanceTo(expectedNormal)).IsLess(1e-3f);
        AssertThat(rig.Pool.Count).IsEqual(0);
    }

    [TestCase]
    public void FastShotsDoNotTunnelThroughThinRidges()
    {
        // 1-vertex-wide ridge 3 m high at x = 0; flat ground elsewhere. 400 m/s covers 13 m per tick.
        var rig = new Rig(Flat(shape: (i, j) => i == 0 ? 3f : 0f));
        rig.Fire(new Vector3(-20, 1.5f, 0), new Vector3(400, 0, 0));
        rig.Ticks(2);
        AssertThat(rig.Impacts.Count).IsEqual(1);
        AssertThat(rig.Impacts[0].Position.X).IsBetween(-1f, 0f);
    }

    [TestCase]
    public void NearestOfStaticAndTerrainWins()
    {
        // Shot travelling +X, descending: the wall at x = 5 is hit before the ground.
        var wall = new WallAtX { X = 5f };
        var rig = new Rig(Flat(), wall);
        rig.Fire(new Vector3(0, 2, 0), new Vector3(300, -30, 0));
        rig.Ticks(1);
        AssertThat(rig.Impacts.Count).IsEqual(1);
        AssertThat(rig.Impacts[0].Surface).IsEqual(ImpactSurface.Static);
        AssertThat(rig.Impacts[0].Position.X).IsEqualApprox(5f, 1e-3f);
        AssertThat(rig.Impacts[0].Normal.X).IsEqual(-1f);

        // Wall far away: the steeper shot hits the ground first.
        var rig2 = new Rig(Flat(), new WallAtX { X = 9f });
        rig2.Fire(new Vector3(0, 2, 0), new Vector3(100, -100, 0));
        rig2.Ticks(1);
        AssertThat(rig2.Impacts[0].Surface).IsEqual(ImpactSurface.Terrain);
        AssertThat(rig2.Impacts[0].Position.X).IsEqualApprox(2f, 0.05f);
    }

    [TestCase]
    public void EachProjectileImpactsOnce()
    {
        var rig = new Rig(Flat());
        for (int i = 0; i < 50; i++) rig.Fire(new Vector3(i - 25, 5, 0), new Vector3(0, -50, 0));
        rig.Ticks(10);
        AssertThat(rig.Impacts.Count).IsEqual(50);
        AssertThat(rig.System.TotalImpacts).IsEqual(50L);
        AssertThat(rig.Pool.Count).IsEqual(0);
    }

    [TestCase]
    public void StepDoesNotAllocate()
    {
        var rig = new Rig(Flat(-1000f)); // far below: nothing hits
        for (int i = 0; i < 1000; i++)
            rig.Fire(new Vector3(i % 50, 10, 0), new Vector3(0, 0.5f, -50), lifetime: 100f);
        rig.Ticks(2); // warm-up
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Ticks(30);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(rig.Pool.Count).IsEqual(1000);
    }

    private sealed class HomingRig
    {
        public readonly ProjectilePool Pool = new(64);
        public readonly DummyTargets Dummies = new();
        public readonly TargetRegistry Targets = new();
        public readonly EventBus Events = new();
        public readonly List<ProjectileImpact> Impacts = new();
        public readonly ProjectileSystem System;

        public HomingRig()
        {
            Targets.Add(Dummies);
            System = new ProjectileSystem(Pool, new SimWorld(), Events, targets: Targets);
            Events.Subscribe((in ProjectileImpact e) => Impacts.Add(e));
        }

        public int Missile(Vector3 pos, Vector3 vel, int target, float turnRate = 4f) => Pool.Spawn(new ProjectileSpawn
        {
            Position = pos, Velocity = vel, Lifetime = 10f, HomingTargetId = target, TurnRate = turnRate, ProximityRadius = 1.5f, Damage = 300f,
        });

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Dummies.Step(Dt);
                System.Step(Dt);
            }
        }
    }

    [TestCase]
    public void HomingMissileTurnsAtMostTurnRateAndProximityHits()
    {
        var rig = new HomingRig();
        int d = rig.Dummies.Add(new Vector3(60, 0, -60));
        int s = rig.Missile(Vector3.Zero, new Vector3(0, 0, -120), DummyTargets.IdOf(d)); // launched 45° off
        var prev = rig.Pool.Velocity[s].Normalized();
        for (int k = 0; k < 120 && rig.Impacts.Count == 0; k++)
        {
            rig.Ticks(1);
            if (!rig.Pool.IsAlive(s)) break;
            var v = rig.Pool.Velocity[s];
            AssertThat(v.Length()).IsEqualApprox(120f, 1e-2f); // speed preserved
            float turned = MathF.Acos(Math.Clamp(v.Normalized().Dot(prev), -1f, 1f));
            AssertThat(turned).IsLessEqual(4f * Dt + 1e-4f);
            prev = v.Normalized();
        }
        AssertThat(rig.Impacts.Count).IsEqual(1);
        AssertThat(rig.Impacts[0].Surface).IsEqual(ImpactSurface.Target);
        AssertThat(rig.Impacts[0].Position.DistanceTo(rig.Dummies.Position[d])).IsLessEqual(1.5f + 1.2f + 1e-3f);
        AssertThat(rig.Impacts[0].Damage).IsEqual(300f);
    }

    [TestCase]
    public void HomingMissileCatchesAMovingTarget()
    {
        var rig = new HomingRig();
        int d = rig.Dummies.Add(new Vector3(0, 0, -100), Vector3.Right, speed: 10f, halfSpan: 40f);
        rig.Missile(Vector3.Zero, new Vector3(0, 0, -120), DummyTargets.IdOf(d));
        rig.Ticks(90);
        AssertThat(rig.Impacts.Count).IsEqual(1);
        AssertThat(rig.Impacts[0].Surface).IsEqual(ImpactSurface.Target);
    }

    [TestCase]
    public void LostTargetMeansStraightFlightAndUnguidedIgnoresTargets()
    {
        var rig = new HomingRig();
        rig.Dummies.Add(new Vector3(0, 0, -50));
        int lost = rig.Missile(Vector3.Zero, new Vector3(120, 0, 0), target: 12345); // no such target
        int unguided = rig.Missile(new Vector3(0, 0, -40), new Vector3(0, 0, -120), target: 0); // passes right through the dummy
        rig.Ticks(5);
        AssertThat(rig.Pool.Velocity[lost] == new Vector3(120, 0, 0)).IsTrue();
        AssertThat(rig.Pool.IsAlive(unguided)).IsTrue();
        AssertThat(rig.Impacts.Count).IsEqual(0);
    }

    [TestCase]
    public void RotateTowardLimitsTheAngle()
    {
        var r = Ballistics.RotateToward(Vector3.Forward, Vector3.Right, 0.1f);
        AssertThat(MathF.Acos(r.Dot(Vector3.Forward))).IsEqualApprox(0.1f, 1e-4f);
        AssertThat(r.X).IsGreater(0f); // turned toward +X
        AssertThat(Ballistics.RotateToward(Vector3.Forward, Vector3.Back, 0.1f).Length()).IsEqualApprox(1f, 1e-5f); // opposite: still unit
        AssertThat(Ballistics.RotateToward(Vector3.Forward, Vector3.Right, 3f) == Vector3.Right).IsTrue();
    }

    [TestCase]
    public void AabbFilterSlabTest()
    {
        var box = new Aabb(new Vector3(0, 0, 0), new Vector3(2, 2, 2));
        AssertThat(StaticAabbFilter.SegmentIntersectsAabb(new Vector3(-1, 1, 1), new Vector3(3, 1, 1), box)).IsTrue();
        AssertThat(StaticAabbFilter.SegmentIntersectsAabb(new Vector3(-1, 3, 1), new Vector3(3, 3, 1), box)).IsFalse();
        AssertThat(StaticAabbFilter.SegmentIntersectsAabb(new Vector3(-2, 1, 1), new Vector3(-1, 1, 1), box)).IsFalse(); // stops short
        AssertThat(StaticAabbFilter.SegmentIntersectsAabb(new Vector3(1, 1, 1), new Vector3(1, 1, 1), box)).IsTrue();    // inside
        var filter = new StaticAabbFilter(new[] { box });
        AssertThat(filter.SegmentMayHit(new Vector3(1, 5, 1), new Vector3(1, -5, 1))).IsTrue();
        AssertThat(filter.SegmentMayHit(new Vector3(5, 5, 5), new Vector3(6, 6, 6))).IsFalse();
    }
#pragma warning restore GdUnit0501
}
