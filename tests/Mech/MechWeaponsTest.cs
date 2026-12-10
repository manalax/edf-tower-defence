namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Mech;
using Bulwark.Sim.Projectiles;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.5: host fire control (rate of fire, sub-tick timing, aim convergence).</summary>
[TestSuite]
public class MechWeaponsTest
{
    private const float Dt = 1f / 30f;

    private static readonly WeaponStats Rifle = new()
    {
        Id = "weapon.test_rifle", Slots = WeaponSlots.Arms, RoundsPerMinute = 600f, ProjectileSpeed = 400f,
        Range = 400f, Damage = 120f, MagazineSize = 40, VisualId = 0,
    };

#pragma warning disable GdUnit0501 // Godot math structs only
    private static WeaponFireInput Input(bool right, bool left = false) => new()
    {
        FireRight = right,
        FireLeft = left,
        AimPoint = new Vector3(0, 0, -100),
        AimForward = Vector3.Forward,
        RightMuzzle = new Vector3(1, 0, 0),
        LeftMuzzle = new Vector3(-1, 0, 0),
    };

    /// <summary>Runs the weapons and moves projectiles one tick at a time (like the clock does).</summary>
    private static (ProjectilePool Pool, List<float> ShotTimes) Hold(MechWeapons w, int ticks, bool right = true, bool left = false)
    {
        var pool = new ProjectilePool(1024);
        var times = new List<float>();
        for (int k = 0; k < ticks; k++)
        {
            int before = pool.Count;
            w.Step(Input(right, left), Dt, pool, ownerId: 1);
            for (int i = before; i < pool.Count; i++)
            {
                int s = pool.ActiveSlot(i);
                times.Add(k * Dt + (Dt - pool.FirstStep[s])); // FirstStep = dt − shot time
            }
        }
        return (pool, times);
    }

    [TestCase]
    public void SixHundredRpmFiresTenShotsPerSecondEvenlySpaced()
    {
        var (pool, times) = Hold(new MechWeapons(Rifle, null), ticks: 30);
        AssertThat(times.Count).IsEqual(10);
        AssertThat(times[0]).IsEqualApprox(0f, 1e-5f); // first shot on the press
        for (int i = 1; i < times.Count; i++)
            AssertThat(times[i] - times[i - 1]).IsEqualApprox(0.1f, 1e-4f);
        AssertThat(pool.OwnerId[pool.ActiveSlot(0)]).IsEqual(1);
    }

    [TestCase]
    public void HighRateOfFireSpawnsSeveralShotsPerTick()
    {
        var mg = Rifle with { RoundsPerMinute = 3000f }; // 50/s ≈ 1.67 per tick
        var (_, times) = Hold(new MechWeapons(mg, null), ticks: 30);
        AssertThat(times.Count).IsEqual(50);
        for (int i = 1; i < times.Count; i++)
            AssertThat(times[i] - times[i - 1]).IsEqualApprox(0.02f, 1e-4f);
    }

    [TestCase]
    public void ReleasingStopsFiringAndTappingCannotBeatTheRate()
    {
        var w = new MechWeapons(Rifle, null);
        var pool = new ProjectilePool(64);
        w.Step(Input(true), Dt, pool, 1);  // shot at t = 0
        w.Step(Input(false), Dt, pool, 1);
        w.Step(Input(true), Dt, pool, 1);  // t = 0.067: too soon
        AssertThat(pool.Count).IsEqual(1);
        w.Step(Input(true), Dt, pool, 1);  // t = 0.1 reached during this tick
        AssertThat(pool.Count).IsEqual(2);
        for (int i = 0; i < 10; i++) w.Step(Input(false), Dt, pool, 1);
        AssertThat(pool.Count).IsEqual(2);
    }

    [TestCase]
    public void ShotsConvergeOnTheAimPoint()
    {
        var (pool, _) = Hold(new MechWeapons(Rifle, null), ticks: 1);
        int s = pool.ActiveSlot(0);
        var expected = (new Vector3(0, 0, -100) - new Vector3(1, 0, 0)).Normalized() * 400f;
        AssertThat(pool.Velocity[s].DistanceTo(expected)).IsLess(1e-3f);
        AssertThat(pool.Position[s] == new Vector3(1, 0, 0)).IsTrue();
        AssertThat(pool.TimeLeft[s]).IsEqualApprox(1f, 1e-5f); // range / speed
        AssertThat(pool.Damage[s]).IsEqual(120f);
    }

    [TestCase]
    public void UnusableAimPointFallsBackToAimDirection()
    {
        var fwd = Vector3.Forward;
        AssertThat(MechWeapons.AimDirection(Vector3.Zero, new Vector3(0, 0, 50), fwd) == fwd).IsTrue(); // behind
        AssertThat(MechWeapons.AimDirection(Vector3.Zero, new Vector3(0, 0, -1), fwd) == fwd).IsTrue(); // too close
        var ok = MechWeapons.AimDirection(Vector3.Zero, new Vector3(10, 0, -100), fwd);
        AssertThat(ok.DistanceTo(new Vector3(10, 0, -100).Normalized())).IsLess(1e-5f);
    }

    [TestCase]
    public void EachArmFiresFromItsOwnMuzzleAndEmptySlotsDoNothing()
    {
        var (both, _) = Hold(new MechWeapons(Rifle, Rifle), ticks: 1, right: true, left: true);
        var xs = Enumerable.Range(0, both.Count).Select(i => both.Position[both.ActiveSlot(i)].X).OrderBy(x => x).ToArray();
        AssertThat(xs).ContainsExactly(-1f, 1f);

        var (none, _) = Hold(new MechWeapons(null, null), ticks: 10, right: true, left: true);
        AssertThat(none.Count).IsEqual(0);
        var (leftOnlyHeld, _) = Hold(new MechWeapons(Rifle, null), ticks: 10, right: false, left: true);
        AssertThat(leftOnlyHeld.Count).IsEqual(0);
    }
    [TestCase]
    public void SoftLockLeadsAMovingTargetSoTheShotHits()
    {
        var w = new MechWeapons(Rifle, null);
        var pool = new ProjectilePool(16);
        var targetPos = new Vector3(-20, 0, -150);
        var targetVel = new Vector3(15, 0, 0);
        var input = Input(true);
        input.HasLockTarget = true;
        input.LockTargetPosition = targetPos;
        input.LockTargetVelocity = targetVel;
        w.Step(input, Dt, pool, 1);
        int s = pool.ActiveSlot(0);

        // Fly the round and the target forward together; they must meet (within a round's 0.2 m radius-ish).
        var shot = pool.Position[s];
        var vel = pool.Velocity[s];
        float closest = float.MaxValue;
        for (float t = 0; t < 1f; t += 0.0005f)
            closest = MathF.Min(closest, (shot + vel * t).DistanceTo(targetPos + targetVel * t));
        AssertThat(closest).IsLess(0.2f);

        // Without a lock the same shot goes to the crosshair and misses the moving target.
        var pool2 = new ProjectilePool(16);
        new MechWeapons(Rifle, null).Step(Input(true), Dt, pool2, 1);
        var v2 = pool2.Velocity[pool2.ActiveSlot(0)];
        AssertThat(v2.Normalized().DistanceTo((new Vector3(0, 0, -100) - new Vector3(1, 0, 0)).Normalized())).IsLess(1e-4f);
    }
#pragma warning restore GdUnit0501
}
