namespace Bulwark.Tests.Sim.Swarm;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.1: the SoA enemy sim (pure; synthetic terrain + goal).</summary>
[TestSuite]
public class EnemySimTest
{
    private const float Dt = 1f / 30f;

    internal static readonly EnemyStats Skitter = new()
    {
        Id = "enemy.skitter", SizeClass = EnemySizeClass.Small, Radius = 0.8f, Height = 0.9f, MaxSpeed = 7f,
        Acceleration = 20f, SpeedVariance = 0.12f, MaxHp = 60f, KillPoints = 1, StrideLength = 1.6f,
        SeparationRadius = 3.0f, SeparationWeight = 2.0f, OverlapPush = 0.8f,
        CorpseHp = 90f, CorpseRadius = 0.8f, CorpseMass = 1f, CorpseThickness = 0.5f,
        AggroRadius = 25f, LeashFactor = 1.5f, MeleeDamage = 90f, MeleeInterval = 1f, MeleeWindup = 0.25f, MeleeReach = 1.0f,
        AttackClipSeconds = 0.4f,
        TargetPriority = new[] { Bulwark.Sim.Combat.TargetKind.Player, Bulwark.Sim.Combat.TargetKind.Squad, Bulwark.Sim.Combat.TargetKind.Emplacement, Bulwark.Sim.Combat.TargetKind.Fob },
    };

#pragma warning disable GdUnit0501 // Godot math structs only
    /// <summary>201×201 terrain (spacing 1, origin −100) with h = 0.1·x (a gentle slope).</summary>
    internal static HeightField Slope()
    {
        var h = new float[201 * 201];
        for (int j = 0; j < 201; j++)
            for (int i = 0; i < 201; i++)
                h[j * 201 + i] = 0.1f * (i - 100);
        return new HeightField(-100, -100, 1, 201, 201, h);
    }

    private sealed class Rig
    {
        public readonly SimWorld World = new();
        public readonly EventBus Events = new();
        public readonly EnemySim Sim;
        public readonly List<EnemyReachedGoal> Arrivals = new();
        public readonly List<EnemySpawned> Spawned = new();
        public readonly List<EnemyDespawned> Despawned = new();

        public Rig(int capacity = 4096, Vector3? goal = null)
        {
            World.SetMap(Slope(), null);
            World.SetObjectives(goal ?? new Vector3(0, 0, 80), 14f, new[] { new Vector3(0, 0, -80) });
            Sim = new EnemySim(new EnemyTypeTable(new[] { Skitter }), World, Events, capacity);
            Events.Subscribe((in EnemyReachedGoal e) => Arrivals.Add(e));
            Events.Subscribe((in EnemySpawned e) => Spawned.Add(e));
            Events.Subscribe((in EnemyDespawned e) => Despawned.Add(e));
        }

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) Sim.Step(Dt);
        }
    }

    [TestCase]
    public void SpawnDespawnAndNetIds()
    {
        var rig = new Rig(capacity: 4);
        var ids = new[] { rig.Sim.Spawn(0, Vector3.Zero), rig.Sim.Spawn(0, Vector3.One), rig.Sim.Spawn(0, Vector3.Left) };
        AssertThat(ids.Distinct().Count()).IsEqual(3);
        AssertThat(ids.All(i => i != 0)).IsTrue();
        AssertThat(rig.Sim.Count).IsEqual(3);
        AssertThat(rig.Spawned.Count).IsEqual(3);

        int slot = rig.Sim.SlotOf(ids[1]);
        rig.Sim.Despawn(slot, DespawnReason.Removed);
        AssertThat(rig.Sim.SlotOf(ids[1])).IsEqual(-1);
        AssertThat(rig.Despawned.Single().NetId).IsEqual(ids[1]);

        ushort next = rig.Sim.Spawn(0, Vector3.Zero);
        AssertThat(next).IsNotEqual(ids[1]); // rolling counter: not immediately reused
        rig.Sim.Spawn(0, Vector3.Zero);
        AssertThat(rig.Sim.Spawn(0, Vector3.Zero)).IsEqual((ushort)0); // full
        AssertThat(rig.Sim.Dropped).IsEqual(1L);
        rig.Sim.Clear();
        AssertThat(rig.Sim.Count).IsEqual(0);
    }

    [TestCase]
    public void NetIdsWrapAndSkipLiveIds()
    {
        var rig = new Rig(capacity: 2);
        ushort keep = rig.Sim.Spawn(0, Vector3.Zero); // id 1 stays alive
        for (int i = 0; i < 70_000; i++)
        {
            ushort id = rig.Sim.Spawn(0, Vector3.Zero);
            AssertThat(id).IsNotEqual(keep);
            rig.Sim.Despawn(rig.Sim.SlotOf(id), DespawnReason.Removed);
        }
        AssertThat(rig.Sim.SlotOf(keep)).IsGreaterEqual(0);
    }

    [TestCase]
    public void WalksStraightAtTheGoalAtItsSpeedWithVariance()
    {
        var rig = new Rig();
        rig.Sim.SeparationEnabled = false; // F2.1 steering in isolation (1 m grid: separation would spread it)
        for (int i = 0; i < 200; i++) rig.Sim.Spawn(0, new Vector3(i % 20 - 10, 0, -80 + i / 20));
        rig.Ticks(30); // 1 s: past the 0.35 s acceleration
        var speeds = new List<float>();
        for (int k = 0; k < rig.Sim.Count; k++)
        {
            int s = rig.Sim.ActiveSlot(k);
            var v = rig.Sim.Velocity[s];
            float speed = new Vector2(v.X, v.Z).Length();
            speeds.Add(speed);
            AssertThat(speed).IsEqualApprox(7f * rig.Sim.SpeedScale[s], 1e-3f);
            AssertThat(rig.Sim.SpeedScale[s]).IsBetween(0.88f, 1.12f);
            var toGoal = new Vector2(0 - rig.Sim.Position[s].X, 80 - rig.Sim.Position[s].Z).Normalized();
            AssertThat(new Vector2(v.X, v.Z).Normalized().Dot(toGoal)).IsGreater(0.9999f);
            AssertThat(rig.Sim.Heading[s]).IsEqualApprox(MathF.Atan2(-v.X, -v.Z), 1e-4f);
        }
        AssertThat(speeds.Max() - speeds.Min()).IsGreater(0.5f); // individuals really differ
    }

    private static Bulwark.Sim.Flow.FlowFieldSnapshot WallField(SimWorld world, out Bulwark.Sim.Flow.CostField cost)
    {
        cost = new Bulwark.Sim.Flow.CostField(new Bulwark.Sim.Flow.FlowGrid(-100, -100, 2, 100, 100));
        cost.RasterizeBox(new Transform3D(Basis.Identity, Vector3.Zero), new Vector3(60, 5, 4), 0.8f); // wall x ∈ [−30, 30] at z = 0
        var snap = Bulwark.Tests.Sim.Flow.FlowTestUtil.Solve(cost, world.Goal!.Value.X, world.Goal!.Value.Z, world.GoalRadius);
        world.SetFlowField(snap);
        return snap;
    }

    [TestCase]
    public void FollowsTheFlowFieldAroundAWallWithoutEnteringIt()
    {
        var rig = new Rig();
        var field = WallField(rig.World, out _);
        ushort id = rig.Sim.Spawn(0, new Vector3(3, 0, -60));
        int s = rig.Sim.SlotOf(id);
        bool everSolid = false;
        int ticks = 0;
        while (rig.Sim.State[s] != EnemyState.AtGoal && ticks++ < 900)
        {
            rig.Sim.Step(Dt);
            everSolid |= field.IsSolidAt(rig.Sim.Position[s].X, rig.Sim.Position[s].Z);
        }
        AssertThat(rig.Sim.State[s]).IsEqual(EnemyState.AtGoal);
        AssertThat(everSolid).IsFalse();
        AssertThat(ticks).IsGreater(470); // longer than the straight 126 m at ~7 m/s (~540 ticks with the detour)
    }

    [TestCase]
    public void SlidesAlongWallsAndPopsOutOfSolids()
    {
        var rig = new Rig();
        var field = WallField(rig.World, out _);
        // Fake a field that points straight into the wall at 45°: per-axis collision keeps the X component.
        for (int c = 0; c < field.DirX.Length; c++) { field.DirX[c] = 0.7071f; field.DirZ[c] = 0.7071f; }
        ushort id = rig.Sim.Spawn(0, new Vector3(0, 0, -6));
        int s = rig.Sim.SlotOf(id);
        rig.Ticks(30);
        var p = rig.Sim.Position[s];
        AssertThat(field.IsSolidAt(p.X, p.Z)).IsFalse();
        AssertThat(p.X).IsGreater(4f);   // slid sideways
        AssertThat(p.Z).IsLessEqual(-3.99f); // but not into it: |z| ≤ 3.8 (2 + 0.8 clearance + half cell) is solid

        // Spawned inside the wall: pushed out to the nearest free cell on the first tick.
        ushort inside = rig.Sim.Spawn(0, new Vector3(-10, 0, 0.5f));
        rig.Ticks(1);
        var q = rig.Sim.Position[rig.Sim.SlotOf(inside)];
        AssertThat(field.IsSolidAt(q.X, q.Z)).IsFalse();
        AssertThat(MathF.Abs(q.Z)).IsLess(6f);
    }

    [TestCase]
    public void WithoutAFieldEnemiesStillWalkStraight()
    {
        var rig = new Rig();
        AssertThat(rig.World.Flow).IsNull();
        ushort id = rig.Sim.Spawn(0, new Vector3(0, 0, -60));
        rig.Ticks(60);
        var p = rig.Sim.Position[rig.Sim.SlotOf(id)];
        AssertThat(MathF.Abs(p.X)).IsLess(0.01f);
        AssertThat(p.Z).IsGreater(-50f);
    }

    [TestCase]
    public void AnimPhaseAdvancesByDistanceOverStride()
    {
        var rig = new Rig();
        ushort id = rig.Sim.Spawn(0, new Vector3(0, 0, -60));
        int s = rig.Sim.SlotOf(id);
        rig.Ticks(30); // reach full speed
        float phase0 = rig.Sim.AnimPhase[s];
        var p0 = rig.Sim.Position[s];
        rig.Ticks(30);
        float travelled = new Vector2(rig.Sim.Position[s].X - p0.X, rig.Sim.Position[s].Z - p0.Z).Length();
        AssertThat(rig.Sim.AnimPhase[s] - phase0).IsEqualApprox(travelled / 1.6f, 1e-3f);
    }

    [TestCase]
    public void SnapsToTheTerrainOnSlopes()
    {
        var rig = new Rig(goal: new Vector3(80, 0, 0));
        rig.Sim.Spawn(0, new Vector3(-80, 50, 0)); // spawn height is ignored
        for (int k = 0; k < 60; k++)
        {
            rig.Ticks(1);
            int s = rig.Sim.ActiveSlot(0);
            var p = rig.Sim.Position[s];
            AssertThat(p.Y).IsEqualApprox(0.1f * p.X + 0.9f, 1e-3f);
        }
    }

    [TestCase]
    public void StopsAtTheGoalAndReportsArrivalOnce()
    {
        var rig = new Rig();
        ushort id = rig.Sim.Spawn(0, new Vector3(0, 0, 40));
        rig.Ticks(30 * 8);
        int s = rig.Sim.SlotOf(id);
        AssertThat(rig.Sim.State[s]).IsEqual(EnemyState.AtGoal);
        var p = rig.Sim.Position[s];
        AssertThat(new Vector2(p.X, p.Z - 80).Length()).IsBetween(14f - 7f * Dt * 1.2f, 14f);
        AssertThat(rig.Arrivals.Count).IsEqual(1);
        AssertThat(rig.Arrivals[0].NetId).IsEqual(id);
        AssertThat(rig.Sim.AtGoalCount).IsEqual(1);
        var before = rig.Sim.Position[s];
        rig.Ticks(30);
        AssertThat(rig.Sim.Position[s] == before).IsTrue();
        rig.Sim.Despawn(s, DespawnReason.Removed);
        AssertThat(rig.Sim.AtGoalCount).IsEqual(0);
    }

    [TestCase]
    public void NoGoalMeansIdle()
    {
        var rig = new Rig();
        rig.World.SetObjectives(null, 0f, null);
        ushort id = rig.Sim.Spawn(0, new Vector3(5, 0, 5));
        rig.Ticks(30);
        var p = rig.Sim.Position[rig.Sim.SlotOf(id)];
        AssertThat(p.X).IsEqual(5f);
        AssertThat(p.Z).IsEqual(5f);
    }

    [TestCase]
    public void LockTargetSourceResolvesLiveEnemiesOnly()
    {
        var rig = new Rig();
        ushort a = rig.Sim.Spawn(0, new Vector3(1, 0, 2));
        rig.Ticks(5);
        AssertThat(rig.Sim.TryGetById(a, out var c)).IsTrue();
        AssertThat(c.Id).IsEqual((int)a);
        AssertThat(c.Radius).IsEqual(0.8f);
        AssertThat(c.Velocity.Length()).IsGreater(0f);
        rig.Sim.Get(0, out var g);
        AssertThat(g.Id).IsEqual((int)a);
        rig.Sim.Despawn(rig.Sim.SlotOf(a), DespawnReason.Killed);
        AssertThat(rig.Sim.TryGetById(a, out _)).IsFalse();
        AssertThat(rig.Sim.TryGetById(0, out _)).IsFalse();
        AssertThat(rig.Sim.TryGetById(1_000_000, out _)).IsFalse();
    }

    [TestCase]
    public void SpawnBurstScattersAroundTheCentre()
    {
        var rig = new Rig();
        int n = rig.Sim.SpawnBurst(0, new Vector3(10, 0, -50), 100, 12f);
        AssertThat(n).IsEqual(100);
        for (int k = 0; k < rig.Sim.Count; k++)
        {
            var p = rig.Sim.Position[rig.Sim.ActiveSlot(k)];
            AssertThat(new Vector2(p.X - 10, p.Z + 50).Length()).IsLessEqual(12f + 1e-3f);
        }
    }

    [TestCase]
    public void TickDoesNotAllocateWith2000Enemies()
    {
        var rig = new Rig();
        var rng = new Random(4);
        for (int i = 0; i < 2000; i++) rig.Sim.Spawn(0, new Vector3((float)rng.NextDouble() * 180 - 90, 0, (float)rng.NextDouble() * 100 - 90));
        rig.Ticks(3);
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Ticks(30);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(rig.Sim.Hash.Count).IsEqual(2000);
    }
#pragma warning restore GdUnit0501
}
