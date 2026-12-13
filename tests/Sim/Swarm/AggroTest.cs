namespace Bulwark.Tests.Sim.Swarm;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.6: aggro decisions, leash, bites through the DamageResolver, enemies never overlap the target.</summary>
[TestSuite]
public class AggroTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private const float Dt = 1f / 30f;

    internal sealed class FakeTarget : IAggroTarget
    {
        public int TargetId { get; init; } = 1;
        public TargetKind Kind { get; init; } = TargetKind.Player;
        public Vector3 FeetPosition { get; set; }
        public float BodyRadius => 1.6f;
        public float BodyHeight => 4f;
        public Vector3 Velocity { get; set; }
        public bool IsAlive { get; set; } = true;
        public float KineticArmour { get; init; } = 400f;
        public float EnergyArmour => 300f;
        public CombatantKind CombatKind => CombatantKind.Player;
        public float Damage;
        public float Impulse;
        public int Hits;
        public readonly List<Vector3> From = new();

        public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId)
        {
            Damage += result.Damage;
            Impulse += result.Impulse;
            Hits++;
            if (From.Count < 64) From.Add(fromDir);
        }
    }

    private static (SimWorld World, EnemySim Sim, AggroTargets Targets) Make(EnemyStats? stats = null)
    {
        var world = new SimWorld();
        world.SetMap(EnemySimTest.Slope(), null);
        world.SetObjectives(new Vector3(0, 0, 80), 14f, new[] { new Vector3(0, 0, -80) });
        var targets = new AggroTargets();
        var sim = new EnemySim(new EnemyTypeTable(new[] { stats ?? EnemySimTest.Skitter }), world, new EventBus()) { Targets = targets };
        return (world, sim, targets);
    }

    private static void Ticks(EnemySim sim, int n)
    {
        for (int i = 0; i < n; i++) sim.Step(Dt);
    }

    [TestCase]
    public void DivertsWithinAggroRangeOnly()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(30, 0, 0) };
        targets.Add(target);
        ushort near = sim.Spawn(0, new Vector3(10, 0, 0));   // 20 m: inside 25
        ushort far = sim.Spawn(0, new Vector3(-20, 0, 0));   // 50 m: outside
        Ticks(sim, DecisionSliceTicks);
        AssertThat(sim.State[sim.SlotOf(near)]).IsEqual(EnemyState.Engaging);
        AssertThat(sim.TargetId[sim.SlotOf(near)]).IsEqual(1);
        AssertThat(sim.State[sim.SlotOf(far)]).IsEqual(EnemyState.Advancing);
    }

    private const int DecisionSliceTicks = EnemySim.DecisionSlices;

    [TestCase]
    public void FobOnlyTypesNeverDivert()
    {
        var fobOnly = EnemySimTest.Skitter with { Id = "enemy.breacher_test", TargetPriority = new[] { TargetKind.Fob } };
        var (_, sim, targets) = Make(fobOnly);
        targets.Add(new FakeTarget { FeetPosition = new Vector3(3, 0, -60) });
        ushort id = sim.Spawn(0, new Vector3(0, 0, -60));
        Ticks(sim, 30);
        AssertThat(sim.State[sim.SlotOf(id)]).IsEqual(EnemyState.Advancing);
    }

    [TestCase]
    public void DecisionsAreTimeSliced()
    {
        var (_, sim, targets) = Make();
        targets.Add(new FakeTarget { FeetPosition = new Vector3(500, 0, 500) });
        sim.SpawnBurst(0, new Vector3(0, 0, -60), 800, 30f);
        for (int t = 0; t < 16; t++)
        {
            sim.Step(Dt);
            AssertThat(sim.LastDecisions).IsBetween(800 / 8 - 1, 800 / 8 + 1);
        }
    }

    [TestCase]
    public void LeashAndDeathReturnToTheFlowField()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(15, 0, -60) };
        targets.Add(target);
        ushort id = sim.Spawn(0, new Vector3(0, 0, -60));
        Ticks(sim, DecisionSliceTicks);
        AssertThat(sim.State[sim.SlotOf(id)]).IsNotEqual(EnemyState.Advancing);
        target.FeetPosition = new Vector3(60, 0, -60); // > 37.5 m leash
        sim.Step(Dt);
        AssertThat(sim.State[sim.SlotOf(id)]).IsEqual(EnemyState.Advancing);
        AssertThat(sim.TargetId[sim.SlotOf(id)]).IsEqual(0);

        target.FeetPosition = new Vector3(sim.Position[sim.SlotOf(id)].X + 5, 0, sim.Position[sim.SlotOf(id)].Z);
        Ticks(sim, DecisionSliceTicks);
        AssertThat(sim.State[sim.SlotOf(id)]).IsNotEqual(EnemyState.Advancing);
        target.IsAlive = false;
        sim.Step(Dt);
        AssertThat(sim.State[sim.SlotOf(id)]).IsEqual(EnemyState.Advancing);
    }

    [TestCase]
    public void BitesLandOncePerSecondThroughTheResolver()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(0, 0, -60) };
        targets.Add(target);
        sim.Spawn(0, new Vector3(4, 0, -60));
        Ticks(sim, 30); // engage and close in
        int hits0 = target.Hits;
        Ticks(sim, 90); // 3 s of biting
        AssertThat(target.Hits - hits0).IsBetween(2, 4);
        float perBite = 90f * 1000f / 1400f;
        AssertThat(target.Damage / target.Hits).IsEqualApprox(perBite, 1e-3f);
        AssertThat(sim.AttackingCount).IsEqual(1);
        // Bite direction points from the enemy to the target (+X → −X here).
        AssertThat(target.From[0].X).IsLess(-0.5f);
    }

    [TestCase]
    public void NoDamageIfTheTargetLeavesReachBeforeTheWindup()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(0, 0, -60) };
        targets.Add(target);
        ushort id = sim.Spawn(0, new Vector3(4, 0, -60));
        for (int t = 0; t < 60 && sim.State[sim.SlotOf(id)] != EnemyState.Attacking; t++) sim.Step(Dt);
        AssertThat(sim.State[sim.SlotOf(id)]).IsEqual(EnemyState.Attacking);
        int hits = target.Hits;
        target.FeetPosition += new Vector3(-6, 0, 0); // steps away at once (before the 0.25 s windup)
        Ticks(sim, 5);
        AssertThat(target.Hits).IsEqual(hits);
    }

    [TestCase]
    public void TwelveBitersDrainAboutSevenHundredSeventyPerSecond()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(0, 0, -60) };
        targets.Add(target);
        for (int i = 0; i < 12; i++)
        {
            float a = i * MathF.Tau / 12f;
            sim.Spawn(0, new Vector3(MathF.Cos(a) * 3.2f, 0, -60 + MathF.Sin(a) * 3.2f));
        }
        Ticks(sim, 30);
        float d0 = target.Damage;
        Ticks(sim, 150); // 5 s
        float perSecond = (target.Damage - d0) / 5f;
        AssertThat(sim.AttackingCount).IsEqual(12);
        AssertThat(perSecond).IsBetween(770f * 0.85f, 770f * 1.15f);
        AssertThat(9000f / perSecond).IsBetween(10f, 14f); // surrounded ≈ 12 s
    }

    [TestCase]
    public void EnemiesNeverOverlapTheTarget()
    {
        var (_, sim, targets) = Make();
        var target = new FakeTarget { FeetPosition = new Vector3(0, 0, -40) };
        targets.Add(target);
        sim.SpawnBurst(0, new Vector3(0, 0, -60), 100, 6f);
        float worst = float.MaxValue;
        for (int t = 0; t < 240; t++)
        {
            sim.Step(Dt);
            for (int i = 0; i < sim.Count; i++)
            {
                var p = sim.Position[sim.ActiveSlot(i)];
                worst = MathF.Min(worst, new Vector2(p.X - 0, p.Z + 40).Length());
            }
        }
        AssertThat(worst).IsGreaterEqual(0.8f + 1.6f - 0.05f);
        AssertThat(sim.AttackingCount).IsGreater(8); // a biting ring formed
    }

    [TestCase]
    public void EngagedSwarmTickDoesNotAllocate()
    {
        var (_, sim, targets) = Make();
        targets.Add(new FakeTarget { FeetPosition = new Vector3(0, 0, -40) });
        sim.SpawnBurst(0, new Vector3(0, 0, -50), 2000, 20f);
        Ticks(sim, 40);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Ticks(sim, 20);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsLessEqual(1024L); // FakeTarget.From list is capped
        AssertThat(sim.EngagedCount).IsGreater(1000);
    }
#pragma warning restore GdUnit0501
}
