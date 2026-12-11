namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using Bulwark.Mech;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.6: lock box, soft-lock, cycling, grace, line of sight, multi-lock, lead (pure).</summary>
[TestSuite]
public class MechFcsTest
{
    private const float Dt = 1f / 30f;

    private static readonly WeaponStats Missile = new()
    {
        Id = "weapon.test_missile", Slots = WeaponSlots.Shoulder, LockOn = true, MaxLocks = 6, LockTimePerLock = 0.3f,
        RoundsPerMinute = 60, ProjectileSpeed = 100, Range = 500, Damage = 1, MagazineSize = 6,
    };

#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
    private sealed class FakeTargets : ILockTargetSource
    {
        public readonly List<LockCandidate> Items = new();

        public int Count => Items.Count;

        public void Get(int index, out LockCandidate candidate) => candidate = Items[index];

        public bool TryGetById(int id, out LockCandidate candidate)
        {
            foreach (var c in Items)
                if (c.Id == id) { candidate = c; return true; }
            candidate = default;
            return false;
        }

        public void Add(int id, Vector3 pos, Vector3 vel = default) => Items.Add(new LockCandidate { Id = id, Position = pos, Velocity = vel, Radius = 1f });

        public void Move(int id, Vector3 pos)
        {
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Id == id) Items[i] = Items[i] with { Position = pos };
        }
    }

    private sealed class WallAtZ : IStaticRaycaster
    {
        public float Z;

        public bool Raycast(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            if ((from.Z - Z) * (to.Z - Z) > 0f || from.Z == to.Z) return false;
            point = from + (to - from) * ((Z - from.Z) / (to.Z - from.Z));
            normal = Vector3.Back;
            return true;
        }
    }

    private sealed class Rig
    {
        public readonly FakeTargets Targets = new();
        public readonly TargetRegistry Registry = new();
        public readonly SimWorld World = new();
        public readonly MechFcs Fcs;
        public FcsInput Input = new() { Head = new Vector3(0, 2, 0) };

        public Rig(WeaponStats? shoulder = null, int bodyMaxLocks = 4)
        {
            Registry.Add(Targets);
            Fcs = new MechFcs(0.35f, 250f, bodyMaxLocks, shoulder);
        }

        /// <summary>Point in the lock box at (bx, by) in units of tanHalf, at distance z.</summary>
        public Vector3 BoxPoint(float bx, float by, float z = 100f) =>
            Input.Head + new Vector3(bx * Fcs.TanHalf * z, by * Fcs.TanHalf * z, -z);

        public void Step(int ticks = 1, bool cycle = false)
        {
            for (int i = 0; i < ticks; i++)
            {
                var input = Input;
                input.CycleLock = cycle && i == 0;
                Fcs.Step(input, Registry, World, Dt);
            }
        }
    }

    [TestCase]
    public void BoxSizeMatchesLockBoxSize()
    {
        var rig = new Rig();
        AssertThat(rig.Fcs.TanHalf).IsEqualApprox(0.35f * MathF.Tan(Mathf.DegToRad(40f)), 1e-6f);
        rig.Targets.Add(1, rig.BoxPoint(0.9f, 0f));
        rig.Targets.Add(2, rig.BoxPoint(1.1f, 0f));
        rig.Targets.Add(3, rig.BoxPoint(0f, -0.9f));
        rig.Targets.Add(4, rig.BoxPoint(0f, 1.1f));
        rig.Step();
        AssertThat(rig.Fcs.CandidateCount).IsEqual(2);
    }

    [TestCase]
    public void RangeAndBehindAreExcluded()
    {
        var rig = new Rig();
        rig.Targets.Add(1, rig.BoxPoint(0, 0, 260f));                 // beyond 250 m
        rig.Targets.Add(2, rig.Input.Head + new Vector3(0, 0, 50f));  // behind
        rig.Step();
        AssertThat(rig.Fcs.CandidateCount).IsEqual(0);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(-1);
    }

    [TestCase]
    public void StaticTargetIsSoftLocked()
    {
        var rig = new Rig();
        rig.Targets.Add(7, rig.BoxPoint(0.3f, 0.2f));
        rig.Step();
        AssertThat(rig.Fcs.PrimaryId).IsEqual(7);
        AssertThat(rig.Fcs.TryGetPrimary(rig.Registry, out var t)).IsTrue();
        AssertThat(t.Id).IsEqual(7);
    }

    [TestCase]
    public void MovingTargetStaysSoftLockedWhileCrossingTheBox()
    {
        var rig = new Rig();
        var start = rig.BoxPoint(-0.9f, 0f);
        var end = rig.BoxPoint(0.9f, 0f);
        rig.Targets.Add(9, start, (end - start) / 1.5f);
        for (int i = 0; i <= 45; i++)
        {
            rig.Targets.Move(9, start.Lerp(end, i / 45f));
            rig.Step();
            AssertThat(rig.Fcs.PrimaryId).IsEqual(9);
        }
    }

    [TestCase]
    public void PrimaryIsStickyAndCycleWalksLeftToRight()
    {
        var rig = new Rig();
        rig.Targets.Add(2, rig.BoxPoint(0.1f, 0f));
        rig.Step();
        AssertThat(rig.Fcs.PrimaryId).IsEqual(2);

        rig.Targets.Add(1, rig.BoxPoint(-0.5f, 0f));
        rig.Targets.Add(3, rig.BoxPoint(0.5f, 0f));
        rig.Targets.Add(4, rig.BoxPoint(0f, 0f)); // dead centre, but doesn't steal the lock
        rig.Step();
        AssertThat(rig.Fcs.PrimaryId).IsEqual(2);

        rig.Step(cycle: true);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(3); // next to the right of x = 0.1
        rig.Step(cycle: true);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(1); // wraps to the leftmost
        rig.Step(cycle: true);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(4);
        rig.Step(cycle: true);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(2);
    }

    [TestCase]
    public void GraceKeepsABrieflyLostLock()
    {
        var rig = new Rig();
        rig.Targets.Add(5, rig.BoxPoint(0.2f, 0f));
        rig.Step();
        rig.Targets.Move(5, rig.BoxPoint(2f, 0f)); // out of the box
        rig.Step(3);                                // 0.1 s
        AssertThat(rig.Fcs.PrimaryId).IsEqual(5);
        rig.Targets.Move(5, rig.BoxPoint(0.2f, 0f));
        rig.Step();
        AssertThat(rig.Fcs.PrimaryId).IsEqual(5);

        rig.Targets.Move(5, rig.BoxPoint(2f, 0f));
        rig.Step(15);                               // 0.5 s
        AssertThat(rig.Fcs.PrimaryId).IsEqual(-1);
    }

    [TestCase]
    public void TerrainAndPropsBlockLocks()
    {
        // Flat ground at 0 with a 6 m ridge across z = −25.
        var heights = new float[101 * 101];
        for (int j = 0; j < 101; j++)
            for (int i = 0; i < 101; i++)
                heights[j * 101 + i] = (j - 50) == -25 ? 6f : 0f;
        var rig = new Rig();
        rig.World.SetMap(new HeightField(-50, -50, 1, 101, 101, heights), null);
        rig.Targets.Add(1, new Vector3(0, 2, -45));
        rig.Step();
        AssertThat(rig.Fcs.CandidateCount).IsEqual(1); // in the box...
        AssertThat(rig.Fcs.PrimaryId).IsEqual(-1);     // ...but hidden

        var rig2 = new Rig();
        rig2.World.SetMap(null, new WallAtZ { Z = -30f });
        rig2.Targets.Add(1, rig2.BoxPoint(0, 0, 60f));
        rig2.Targets.Add(2, rig2.BoxPoint(0.3f, 0, 20f)); // in front of the wall
        rig2.Step();
        AssertThat(rig2.Fcs.PrimaryId).IsEqual(2);
    }

    [TestCase]
    public void MissileGetsNLocksOverTime()
    {
        var rig = new Rig(Missile, bodyMaxLocks: 4);
        AssertThat(rig.Fcs.MaxLocks).IsEqual(4); // min(weapon 6, body 4)
        rig.Targets.Add(1, rig.BoxPoint(0f, 0f));
        rig.Step(34); // 1.133 s → 3 locks
        AssertThat(rig.Fcs.TotalLocks).IsEqual(3);
        rig.Step(2);  // 1.2 s → 4
        AssertThat(rig.Fcs.TotalLocks).IsEqual(4);
        AssertThat(rig.Fcs.LocksOn(1)).IsEqual(4);
        rig.Step(60);
        AssertThat(rig.Fcs.TotalLocks).IsEqual(4); // capped
    }

    [TestCase]
    public void LocksSpreadRoundRobinAndDropWhenTargetsLeave()
    {
        var rig = new Rig(Missile, bodyMaxLocks: 4);
        rig.Targets.Add(1, rig.BoxPoint(-0.2f, 0f));
        rig.Targets.Add(2, rig.BoxPoint(0.3f, 0f));
        rig.Step(36);
        AssertThat(rig.Fcs.LocksOn(1)).IsEqual(2);
        AssertThat(rig.Fcs.LocksOn(2)).IsEqual(2);

        rig.Targets.Move(2, rig.BoxPoint(3f, 0f)); // leaves the box
        rig.Step(10);
        AssertThat(rig.Fcs.LocksOn(2)).IsEqual(0);
        AssertThat(rig.Fcs.TotalLocks).IsGreaterEqual(2);
        rig.Step(30);
        AssertThat(rig.Fcs.LocksOn(1)).IsEqual(4); // refilled on the remaining target

        rig.Fcs.ClearLocks();
        AssertThat(rig.Fcs.TotalLocks).IsEqual(0);
    }

    [TestCase]
    public void NoLockOnWeaponMeansNoLocks()
    {
        var rig = new Rig(shoulder: null);
        rig.Targets.Add(1, rig.BoxPoint(0f, 0f));
        rig.Step(60);
        AssertThat(rig.Fcs.MaxLocks).IsEqual(0);
        AssertThat(rig.Fcs.TotalLocks).IsEqual(0);
        AssertThat(rig.Fcs.PrimaryId).IsEqual(1); // soft-lock still works
    }

    [TestCase]
    public void InterceptPointIsWhereShotAndTargetMeet()
    {
        var shooter = new Vector3(1, 2, 3);
        var pos = new Vector3(30, 5, -120);
        var vel = new Vector3(-12, 0, 20);
        const float speed = 400f;
        var p = MechFcs.InterceptPoint(shooter, pos, vel, speed);
        float t = (p - pos).Length() / vel.Length();
        AssertThat(MathF.Abs((p - shooter).Length() - speed * t)).IsLess(1e-2f);
        AssertThat((pos + vel * t).DistanceTo(p)).IsLess(1e-3f);

        // A static target: aim straight at it. A target faster than the shot, running away: no solution.
        AssertThat(MechFcs.InterceptPoint(shooter, pos, Vector3.Zero, speed) == pos).IsTrue();
        AssertThat(MechFcs.InterceptPoint(Vector3.Zero, new Vector3(0, 0, -100), new Vector3(0, 0, -50), 10f) == new Vector3(0, 0, -100)).IsTrue();
    }

    [TestCase]
    public void EnemiesFromTheSwarmAreLockable()
    {
        var world = new SimWorld();
        world.SetObjectives(new Vector3(0, 0, -500), 10f, null);
        var enemies = new Bulwark.Sim.Swarm.EnemySim(
            new Bulwark.Sim.Swarm.EnemyTypeTable(new[] { Bulwark.Tests.Sim.Swarm.EnemySimTest.Skitter }), world, null);
        ushort id = enemies.Spawn(0, new Vector3(3, 2, -80));
        var registry = new TargetRegistry();
        registry.Add(enemies);
        var fcs = new MechFcs(0.35f, 250f, 4, Missile);
        for (int i = 0; i < 40; i++)
        {
            enemies.Step(Dt);
            fcs.Step(new FcsInput { Head = new Vector3(0, 2, 0) }, registry, world, Dt);
        }
        AssertThat(fcs.PrimaryId).IsEqual((int)id);
        AssertThat(fcs.LocksOn(id)).IsEqual(4);
    }

    [TestCase]
    public void StepDoesNotAllocate()
    {
        var rig = new Rig(Missile);
        var rng = new Random(3);
        for (int i = 0; i < 500; i++)
            rig.Targets.Add(i + 1, rig.BoxPoint((float)rng.NextDouble() * 3 - 1.5f, (float)rng.NextDouble() * 3 - 1.5f, 50 + (float)rng.NextDouble() * 150));
        rig.Step(5);
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Step(30, cycle: true);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(rig.Fcs.CandidateCount).IsEqual(MechFcs.MaxCandidates);
    }
#pragma warning restore GdUnit0501
}
