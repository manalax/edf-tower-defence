namespace Bulwark.Tests.Sim.Corpses;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Tests.Sim.Combat;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.5: physical corpses (pure).</summary>
[TestSuite]
public class CorpseSimTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private sealed class FakePusher : IBodyPusher
    {
        public Vector3 PusherPosition { get; set; }
        public Vector3 PusherVelocity { get; set; }
        public float PusherRadius => 1.6f;
        public float PusherHeight => 4f;
    }

    [TestCase]
    public void KillLeavesACorpseThatLandsSlidesAndRollsOver()
    {
        var rig = new CombatRig(goal: false);
        ushort id = rig.Enemies.Spawn(0, new Vector3(0, 0, -20));
        rig.Enemies.Step(CombatRig.Dt);
        rig.Enemies.ApplyDamage(rig.Enemies.SlotOf(id), 100f, 6f, Vector3.Forward, 1);
        AssertThat(rig.Corpses.Count).IsEqual(1);
        int c = rig.Corpses.ActiveSlot(0);
        AssertThat(rig.Corpses.Velocity[c].Z).IsLess(-5f);
        rig.Ticks(60);
        var p = rig.Corpses.Position[c];
        AssertThat(p.Z).IsLess(-21f);                              // slid along the shot
        AssertThat(rig.Corpses.Velocity[c].Length()).IsLess(0.01f); // friction stopped it
        AssertThat(p.Y).IsEqualApprox(rig.Ground(p.X, p.Z) + 0.25f, 0.02f);
        float roll = rig.Corpses.Roll[c];
        AssertThat(MathF.Abs(MathF.IEEERemainder(roll - MathF.PI, MathF.Tau))).IsLess(0.1f); // on its back
    }

    [TestCase]
    public void NewerCorpsesPileOnOlderOnes()
    {
        var rig = new CombatRig(goal: false);
        for (int i = 0; i < 12; i++) rig.Corpses.Spawn(0, new Vector3(0.05f * i, 0, 0), Vector3.Zero, 0f);
        rig.Ticks(60);
        float pile = rig.Corpses.PileHeightAt(0, 0, 0.5f);
        AssertThat(pile).IsGreater(0.75f); // more than one layer (thickness 0.5)
        float maxY = 0f;
        for (int i = 0; i < rig.Corpses.Count; i++) maxY = MathF.Max(maxY, rig.Corpses.Position[rig.Corpses.ActiveSlot(i)].Y);
        AssertThat(maxY - rig.Ground(0, 0)).IsGreater(0.7f);
    }

    [TestCase]
    public void FifoCapSinksTheOldest()
    {
        var rig = new CombatRig(goal: false);
        for (int i = 0; i < CorpseSim.MaxCorpses; i++) rig.Corpses.Spawn(0, new Vector3(i % 25 * 2 - 25, 0, i / 25 * 2 - 25), Vector3.Zero, 0f);
        int first = Enumerable.Range(0, rig.Corpses.Count).Select(rig.Corpses.ActiveSlot).OrderBy(s => rig.Corpses.Seq[s]).First();
        rig.Corpses.Spawn(0, new Vector3(40, 0, 40), Vector3.Zero, 0f);
        AssertThat(rig.Corpses.ActiveCount).IsEqual(CorpseSim.MaxCorpses);
        AssertThat(rig.Corpses.State[first]).IsEqual(CorpseState.Sinking);
        rig.Ticks(40);
        AssertThat(rig.Corpses.IsAlive(first)).IsFalse();
        AssertThat(rig.Corpses.Count).IsEqual(CorpseSim.MaxCorpses);
        for (int i = 0; i < 100; i++) rig.Corpses.Spawn(0, new Vector3(i % 10, 0, 50 + i / 10), Vector3.Zero, 0f);
        AssertThat(rig.Corpses.ActiveCount).IsEqual(CorpseSim.MaxCorpses);
        AssertThat(rig.Corpses.Count).IsLessEqual(rig.Corpses.Capacity);
    }

    [TestCase]
    public void CorpsesStayOutOfSolidCells()
    {
        var rig = new CombatRig(goal: false);
        var cost = new CostField(new FlowGrid(-100, -100, 2, 100, 100));
        cost.RasterizeBox(new Transform3D(Basis.Identity, new Vector3(0, 0, -10)), new Vector3(20, 4, 2), 0.8f);
        rig.World.SetFlowField(Bulwark.Tests.Sim.Flow.FlowTestUtil.Solve(cost, 0, 80, 14f));
        int c = rig.Corpses.Spawn(0, new Vector3(0, 0, -2), new Vector3(0, 2, -25), 0f); // flung at the wall
        for (int i = 0; i < 60; i++)
        {
            rig.Tick();
            var p = rig.Corpses.Position[c];
            AssertThat(rig.World.Flow!.IsSolidAt(p.X, p.Z)).IsFalse();
        }
    }

    [TestCase]
    public void WalkersShoveAndMechsPushCorpses()
    {
        var rig = new CombatRig();
        int c = rig.Corpses.Spawn(0, new Vector3(0, 0, 0), Vector3.Zero, 0f);
        rig.Ticks(10);
        var start = rig.Corpses.Position[c];
        for (int i = 0; i < 30; i++) rig.Enemies.Spawn(0, new Vector3((i % 5 - 2) * 0.4f, 0, -6 - i / 5 * 1.5f));
        rig.Ticks(90);
        AssertThat(rig.Corpses.Position[c].Z - start.Z).IsGreater(1f); // drifted toward the goal (+Z) with the walkers

        var pusher = new FakePusher { PusherPosition = rig.Corpses.Position[c] + new Vector3(-1f, -0.3f, 0), PusherVelocity = new Vector3(8, 0, 0) };
        rig.Corpses.Pushers.Add(pusher);
        rig.Corpses.Step(CombatRig.Dt);
        var p = rig.Corpses.Position[c];
        AssertThat(new Vector2(p.X - pusher.PusherPosition.X, p.Z - pusher.PusherPosition.Z).Length()).IsGreaterEqual(1.6f + 0.8f - 0.01f);
        AssertThat(rig.Corpses.Velocity[c].X).IsGreater(1f);
    }

    [TestCase]
    public void EnemiesCrawlOverPilesAndSlowDown()
    {
        var rig = new CombatRig();
        for (int i = 0; i < 40; i++) rig.Corpses.Spawn(0, new Vector3((i % 8 - 4) * 0.5f, 0, 10 + i / 8 * 0.4f), Vector3.Zero, 0f);
        rig.Ticks(30);
        ushort id = rig.Enemies.Spawn(0, new Vector3(0, 0, 0));
        float maxRise = 0f, minSpeed = float.MaxValue;
        for (int t = 0; t < 60; t++)
        {
            rig.Tick();
            int s = rig.Enemies.SlotOf(id);
            var p = rig.Enemies.Position[s];
            maxRise = MathF.Max(maxRise, p.Y - (rig.Ground(p.X, p.Z) + 0.9f));
            if (rig.Enemies.PileHeight[s] > EnemySim.CrawlThreshold) minSpeed = MathF.Min(minSpeed, rig.Enemies.Velocity[s].Length());
        }
        AssertThat(maxRise).IsGreater(0.3f);
        AssertThat(minSpeed).IsLess(7f * 1.12f * EnemySim.CrawlSpeedFactor + 0.05f);
    }

    /// <summary>
    /// Playtest bug: in dense piles, settled corpses popped up and down between ticks (up to 2.8 m), which showed
    /// as flickering. A settled pile must stay still.
    /// </summary>
    [TestCase]
    public void DensePilesStayStillOnceSettled()
    {
        var rig = new CombatRig(goal: false);
        var rng = new Random(1);
        const int n = 400;
        float side = MathF.Sqrt(n) * 0.5f; // ~4 bodies per m², several layers deep
        for (int i = 0; i < n; i++)
            rig.Corpses.Spawn(0, new Vector3((float)rng.NextDouble() * side, 0, (float)rng.NextDouble() * side), Vector3.Zero, (float)rng.NextDouble() * 6f);
        rig.Ticks(600);
        var c = rig.Corpses;
        var y = new float[c.Capacity];
        float maxDy = 0f, maxY = 0f;
        for (int t = 0; t < 120; t++)
        {
            for (int i = 0; i < c.Count; i++) { int s = c.ActiveSlot(i); y[s] = c.Position[s].Y; }
            rig.Ticks(1);
            for (int i = 0; i < c.Count; i++)
            {
                int s = c.ActiveSlot(i);
                maxDy = MathF.Max(maxDy, MathF.Abs(c.Position[s].Y - y[s]));
                maxY = MathF.Max(maxY, c.Position[s].Y - rig.Ground(c.Position[s].X, c.Position[s].Z));
            }
        }
        AssertThat(maxDy).IsLess(0.01f);
        AssertThat(maxY).IsGreater(0.7f); // still piled, not flattened
    }

    [TestCase]
    public void DeterministicPiles()
    {
        Vector3[] Run()
        {
            var rig = new CombatRig();
            rig.Enemies.SpawnBurst(0, new Vector3(0, 0, -40), 200, 10f);
            for (int t = 0; t < 90; t++)
            {
                if (t % 3 == 0) rig.Fire(new Vector3(t % 20 - 10, 1.5f, -5), new Vector3(0, -0.02f, -1), 45f);
                rig.Tick();
            }
            return Enumerable.Range(0, rig.Corpses.Count).Select(i => rig.Corpses.Position[rig.Corpses.ActiveSlot(i)]).ToArray();
        }
        var a = Run();
        var b = Run();
        AssertThat(a.Length).IsGreater(0);
        AssertThat(a.SequenceEqual(b)).IsTrue();
    }

    [TestCase]
    public void KillStatsCountByOwner()
    {
        var events = new EventBus();
        var stats = new KillStats(events);
        events.Publish(new EnemyKilled(1, 0, Vector3.Zero, Vector3.Zero, 0f, 3));
        events.Publish(new EnemyKilled(2, 0, Vector3.Zero, Vector3.Zero, 0f, 3));
        events.Publish(new EnemyKilled(3, 0, Vector3.Zero, Vector3.Zero, 0f, 4));
        events.Publish(new ProjectileImpact(Vector3.Zero, Vector3.Up, ImpactSurface.Enemy, 0, 3, 45f, 0));
        AssertThat(stats.Total).IsEqual(3);
        AssertThat(stats.KillsBy(3)).IsEqual(2);
        AssertThat(stats.KillsBy(4)).IsEqual(1);
        AssertThat(stats.Hits).IsEqual(1);
        AssertThat(stats.MsSinceLastHit(3)).IsLess(1000.0);
        AssertThat(double.IsInfinity(stats.MsSinceLastHit(4))).IsTrue();
    }
#pragma warning restore GdUnit0501
}
