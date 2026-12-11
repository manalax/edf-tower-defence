namespace Bulwark.Tests.Sim.Flow;

using System;
using Bulwark.Sim.Flow;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static Bulwark.Tests.Sim.Flow.FlowTestUtil;

/// <summary>F2.3: fast-marching integration field and direction field.</summary>
[TestSuite]
public class FlowSolverTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private static FlowGrid Grid() => new(-100, -100, 2, 100, 100);

    [TestCase]
    public void OpenGroundDistanceIsEuclidean()
    {
        var g = Grid();
        var f = Solve(new CostField(g), 0, 0, 14f);
        foreach (var (x, z) in new[] { (60f, 0f), (0f, -70f), (50f, 50f), (-40f, 70f), (80f, -30f) })
        {
            int i = g.ColumnOf(x), j = g.RowOf(z);
            float cx = g.CenterX(i), cz = g.CenterZ(j), r = MathF.Sqrt(cx * cx + cz * cz);
            float t = f.Distance[g.Index(i, j)];
            float expected = r - 14f; // from the edge of the seed disc
            // First-order FMM: within one cell (seed edge quantization) + 3% (diagonal overestimate).
            AssertThat(MathF.Abs(t - expected)).OverrideFailureMessage($"T {t} vs {expected} at {x},{z}").IsLessEqual(2f + 0.03f * expected);
            // The direction field points straight at the goal (what enemies actually follow).
            f.SampleDirection(cx, cz, out float dx, out float dz);
            float cos = (-cx * dx - cz * dz) / r;
            AssertThat(cos).OverrideFailureMessage($"direction off by {MathF.Acos(Math.Min(cos, 1f)) * 57.3f}° at {x},{z}").IsGreater(MathF.Cos(3f * MathF.PI / 180f));
        }
        AssertThat(f.ReachableCells).IsEqual(g.CellCount);
    }

    [TestCase]
    public void RoutesAroundAWallWithoutEnteringIt()
    {
        var g = Grid();
        var cost = new CostField(g);
        cost.RasterizeBox(new Transform3D(Basis.Identity, new Vector3(0, 0, 0)), new Vector3(60, 5, 4), 0.8f); // wall across x ∈ [−30, 30]
        var f = Solve(cost, 0, 60, 6f);
        var (length, hitSolid) = Trace(f, 2, -60, 0, 60, 6f);
        AssertThat(float.IsFinite(length)).IsTrue();
        AssertThat(hitSolid).IsFalse();
        AssertThat(length).IsGreater(125f); // straight to the goal disc: 114 m; around the wall end: ≈ 128 m+
        // Right behind the wall the field points sideways, not into it.
        f.SampleDirection(10, -5, out float dx, out float dz);
        AssertThat(MathF.Abs(dx)).IsGreater(MathF.Abs(dz));
    }

    [TestCase]
    public void EnclosedRegionIsUnreachable()
    {
        var g = Grid();
        var cost = new CostField(g);
        for (int k = -10; k <= 10; k++) // hollow square ring 40 m wide around (−50, −50)
        {
            cost.RasterizeAabb(new Aabb(new Vector3(-70, 0, -50 + k * 2), new Vector3(1, 1, 1)), 0f);
            cost.RasterizeAabb(new Aabb(new Vector3(-30, 0, -50 + k * 2), new Vector3(1, 1, 1)), 0f);
            cost.RasterizeAabb(new Aabb(new Vector3(-50 + k * 2, 0, -70), new Vector3(1, 1, 1)), 0f);
            cost.RasterizeAabb(new Aabb(new Vector3(-50 + k * 2, 0, -30), new Vector3(1, 1, 1)), 0f);
        }
        var f = Solve(cost, 50, 50, 4f);
        int inside = g.IndexOf(-50, -50);
        AssertThat(float.IsPositiveInfinity(f.Distance[inside])).IsTrue();
        AssertThat(f.SampleDirection(-50, -50, out _, out _)).IsFalse();
    }

    [TestCase]
    public void BreachCostDetoursWhenOpenAndBreachesWhenSealed()
    {
        var g = Grid();
        // Open: a 40 m blocker wall, short detour → the route goes around (never crosses blocker cells).
        var open = new CostField(g);
        var wall = new System.Collections.Generic.List<int>();
        for (int i = g.ColumnOf(-20); i <= g.ColumnOf(20); i++) wall.Add(g.Index(i, g.RowOf(0)));
        open.SetBlocker(1, wall.ToArray(), 40f);
        var fo = Solve(open, 0, 60, 6f);
        var (_, crossed) = Trace(fo, 0, -60, 0, 60, 6f);
        AssertThat(crossed).IsFalse();

        // Sealed: a one-cell blocker square around the goal → crossing its side straight on adds one breach (40 m).
        var sealedCost = new CostField(g);
        var ring = new System.Collections.Generic.List<int>();
        int i0 = g.ColumnOf(-20), i1 = g.ColumnOf(20), j0 = g.RowOf(40), j1 = g.RowOf(80);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (i == i0 || i == i1 || j == j0 || j == j1) ring.Add(g.Index(i, j));
        sealedCost.SetBlocker(2, ring.ToArray(), 40f);
        var fs = Solve(sealedCost, 0, 60, 6f);
        float t = fs.Distance[g.IndexOf(0, -40)];
        float straight = 100f - 6f;
        AssertThat(t).IsBetween(straight + 36f, straight + 46f);
        AssertThat(float.IsFinite(t)).IsTrue();
    }

    [TestCase]
    public void ResolveDoesNotAllocate()
    {
        var g = Grid();
        var cost = new CostField(g);
        cost.RasterizeCircle(0, 0, 10, 0.8f);
        var solver = new FlowSolver(g);
        var snap = new FlowFieldSnapshot(g);
        cost.ComposeInto(solver.Slowness, snap.Kind);
        solver.Solve(snap, 50, 50, 6f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        solver.Solve(snap, 50, 50, 6f);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
#pragma warning restore GdUnit0501
}
