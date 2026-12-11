namespace Bulwark.Tests.Sim.Swarm;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.4: neighbour separation, overlap, spread past obstacles, contact arrival at the FOB (pure).</summary>
[TestSuite]
public class SeparationTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private const float Dt = 1f / 30f;
    private const float Diameter = 1.6f;

    private static (SimWorld World, EnemySim Sim) Make(bool separation = true)
    {
        var world = new SimWorld();
        world.SetMap(EnemySimTest.Slope(), null);
        world.SetObjectives(new Vector3(0, 0, 80), 14f, new[] { new Vector3(0, 0, -80) });
        var sim = new EnemySim(new EnemyTypeTable(new[] { EnemySimTest.Skitter }), world, null) { SeparationEnabled = separation };
        return (world, sim);
    }

    private static void Ticks(EnemySim sim, int n)
    {
        for (int i = 0; i < n; i++) sim.Step(Dt);
    }

    [TestCase]
    public void TwoEnemiesAtOneSpotSeparateDeterministically()
    {
        Vector3[] Run()
        {
            var (_, sim) = Make();
            ushort a = sim.Spawn(0, new Vector3(0, 0, -60)), b = sim.Spawn(0, new Vector3(0, 0, -60));
            Ticks(sim, 30);
            return new[] { sim.Position[sim.SlotOf(a)], sim.Position[sim.SlotOf(b)] };
        }
        var first = Run();
        var second = Run();
        float d = new Vector2(first[0].X - first[1].X, first[0].Z - first[1].Z).Length();
        AssertThat(d).IsGreaterEqual(Diameter * 0.98f);
        AssertThat(first[0]).IsEqual(second[0]);
        AssertThat(first[1]).IsEqual(second[1]);
    }

    [TestCase]
    public void MovingCrowdBarelyOverlaps()
    {
        var (_, sim) = Make();
        sim.SpawnBurst(0, new Vector3(0, 0, -80), 500, 12f); // starts heavily overlapped
        Ticks(sim, 4 * 30);
        float on = sim.OverlapFraction();

        var (_, off) = Make(separation: false);
        off.SpawnBurst(0, new Vector3(0, 0, -80), 500, 12f);
        Ticks(off, 4 * 30);
        float without = off.OverlapFraction();

        AssertThat(on).OverrideFailureMessage($"deep-overlap fraction {on:0.000} (without separation {without:0.000})").IsLess(0.05f);
        AssertThat(without).IsGreater(on * 3f); // the metric really measures stacking
    }

    [TestCase]
    public void SwarmStaysSeveralAbreastPastAWall()
    {
        (float Left, float Right) Spread(bool separation)
        {
            var (world, sim) = Make(separation);
            var cost = new CostField(new FlowGrid(-100, -100, 2, 100, 100));
            cost.RasterizeBox(new Transform3D(Basis.Identity, Vector3.Zero), new Vector3(60, 5, 4), 0.8f); // wall x ∈ [−30, 30] at z = 0
            world.SetFlowField(Bulwark.Tests.Sim.Flow.FlowTestUtil.Solve(cost, 0, 80, 14f));
            sim.SpawnBurst(0, new Vector3(0, 0, -60), 300, 10f);
            var left = new List<float>();
            var right = new List<float>();
            var crossed = new HashSet<ushort>();
            for (int t = 0; t < 30 * 40 && crossed.Count < sim.Count; t++)
            {
                sim.Step(Dt);
                for (int i = 0; i < sim.Count; i++)
                {
                    int s = sim.ActiveSlot(i);
                    if (sim.Position[s].Z < 0f || sim.PrevPosition[s].Z >= 0f || !crossed.Add(sim.NetId[s])) continue;
                    (sim.Position[s].X < 0 ? left : right).Add(sim.Position[s].X);
                }
            }
            static float P90MinusP10(List<float> v)
            {
                if (v.Count < 10) return 0f;
                v.Sort();
                return v[(int)(v.Count * 0.9f)] - v[(int)(v.Count * 0.1f)];
            }
            return (P90MinusP10(left), P90MinusP10(right));
        }
        var (l, r) = Spread(true);
        var (l0, r0) = Spread(false);
        AssertThat(l).OverrideFailureMessage($"left spread {l:0.0} m (without separation {l0:0.0})").IsGreaterEqual(4 * Diameter);
        AssertThat(r).OverrideFailureMessage($"right spread {r:0.0} m (without separation {r0:0.0})").IsGreaterEqual(4 * Diameter);
        AssertThat(l + r).IsGreater(l0 + r0);
    }

    [TestCase]
    public void ArrivedEnemiesFormAFixedCrowdNearTheFob()
    {
        var (world, sim) = Make();
        sim.SpawnBurst(0, new Vector3(0, 0, 30), 150, 8f);
        Ticks(sim, 15 * 30);
        // Stop-gap arrival (GDD §17): the near side fills out to GoalRadius + 6 m, later ones press at its edge.
        AssertThat(sim.AtGoalCount).IsGreater(50);
        for (int i = 0; i < sim.Count; i++)
        {
            var q = sim.Position[sim.ActiveSlot(i)];
            AssertThat(new Vector2(q.X, q.Z - 80).Length()).IsLess(world.GoalRadius + EnemySim.ContactArrivalMargin + 8f);
        }
        var arrived = new Dictionary<ushort, Vector3>();
        for (int i = 0; i < sim.Count; i++)
        {
            int s = sim.ActiveSlot(i);
            if (sim.State[s] != EnemyState.AtGoal) continue;
            var p = sim.Position[s];
            AssertThat(new Vector2(p.X, p.Z - 80).Length()).IsLessEqual(world.GoalRadius + EnemySim.ContactArrivalMargin + 0.01f);
            arrived[sim.NetId[s]] = p;
        }
        Ticks(sim, 60);
        foreach (var (id, p) in arrived) AssertThat(sim.Position[sim.SlotOf(id)]).IsEqual(p); // arrived enemies hold
        AssertThat(sim.OverlapFraction()).IsLess(0.2f); // compressed at the edge, but not stacked
    }
#pragma warning restore GdUnit0501
}
