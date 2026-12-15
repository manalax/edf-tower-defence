namespace Bulwark.Tests.Sim.Squads;

using System;
using System.Collections.Generic;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Squads;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F4.5: grid A* for squads (pure).</summary>
[TestSuite]
public class GridPathfinderTest
{
    private static readonly FlowGrid Grid = new(-50f, -50f, 2f, 50, 50); // 100 × 100 m

#pragma warning disable GdUnit0501 // Godot math structs only
    private static float Length(Vector3 from, List<Vector3> wps)
    {
        float l = 0f;
        var p = from;
        foreach (var w in wps) { l += new Vector2(w.X - p.X, w.Z - p.Z).Length(); p = w; }
        return l;
    }

    [TestCase]
    public void OpenGroundIsAStraightLine()
    {
        var pf = new GridPathfinder(Grid);
        var wps = new List<Vector3>();
        AssertThat(pf.FindPath(new Vector3(-30, 0, -30), new Vector3(30, 0, 20), _ => true, wps)).IsTrue();
        AssertThat(wps.Count).IsEqual(1);
        AssertThat(wps[^1]).IsEqual(new Vector3(30, 0, 20));
    }

    [TestCase]
    public void RoutesAroundAWallAndNeverCrossesIt()
    {
        var pf = new GridPathfinder(Grid);
        // A wall at x ∈ [−2, 2), z < 30: go around its top end.
        bool Walk(int c)
        {
            float x = Grid.CenterX(c % Grid.Width), z = Grid.CenterZ(c / Grid.Width);
            return !(x > -2f && x < 2f && z < 30f);
        }
        var wps = new List<Vector3>();
        var from = new Vector3(-20, 0, 0);
        pf.FindPath(from, new Vector3(20, 0, 0), Walk, wps);
        AssertThat(Length(from, wps)).IsGreater(60f);
        AssertThat(wps[^1]).IsEqual(new Vector3(20, 0, 0));
        // Every leg is walkable.
        var p = from;
        foreach (var w in wps)
        {
            for (int s = 0; s <= 40; s++)
            {
                var q = p.Lerp(w, s / 40f);
                AssertThat(Walk(Grid.IndexOf(q.X, q.Z))).IsTrue();
            }
            p = w;
        }
    }

    [TestCase]
    public void UnreachableGoalGoesToTheNearestReachableCell()
    {
        var pf = new GridPathfinder(Grid);
        // Goal enclosed by a ring of walls.
        bool Walk(int c)
        {
            float x = Grid.CenterX(c % Grid.Width), z = Grid.CenterZ(c / Grid.Width);
            float d = MathF.Max(MathF.Abs(x - 20f), MathF.Abs(z));
            return !(d > 5f && d < 8f);
        }
        var wps = new List<Vector3>();
        pf.FindPath(new Vector3(-20, 0, 0), new Vector3(20, 0, 0), Walk, wps);
        var end = wps[^1];
        AssertThat(MathF.Max(MathF.Abs(end.X - 20f), MathF.Abs(end.Z))).IsBetween(8f, 11f); // just outside the ring
    }

    [TestCase]
    public void NoAllocationAfterWarmUp()
    {
        var pf = new GridPathfinder(Grid);
        var wps = new List<Vector3>(64);
        Func<int, bool> walk = c => (c % 7) != 3 || c % 50 > 40;
        pf.FindPath(new Vector3(-40, 0, -40), new Vector3(40, 0, 40), walk, wps);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++) pf.FindPath(new Vector3(-40, 0, -40 + i), new Vector3(40, 0, 40 - i), walk, wps);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
#pragma warning restore GdUnit0501
}
