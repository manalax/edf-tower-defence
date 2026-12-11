namespace Bulwark.Tests.Sim.Swarm;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.1: the swarm spatial hash (counting-sort uniform grid).</summary>
[TestSuite]
public class SpatialHashTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private static (Vector3[] Pos, int[] Active) RandomPoints(int n, int seed, float extent = 100f)
    {
        var rng = new Random(seed);
        var pos = new Vector3[n + 10];
        var active = new int[n];
        for (int i = 0; i < n; i++)
        {
            int slot = i + 5; // slots needn't be contiguous
            pos[slot] = new Vector3((float)(rng.NextDouble() * 2 - 1) * extent, (float)rng.NextDouble() * 5, (float)(rng.NextDouble() * 2 - 1) * extent);
            active[i] = slot;
        }
        return (pos, active);
    }

    [TestCase]
    public void QueryMatchesBruteForce()
    {
        var (pos, active) = RandomPoints(2000, 1);
        var hash = new SpatialHash(-100, -100, 100, 100, 4f, 4096);
        hash.Rebuild(pos, active, active.Length);
        AssertThat(hash.Count).IsEqual(2000);
        var buffer = new int[4096];
        var rng = new Random(2);
        foreach (float radius in new[] { 0.5f, 3f, 4f, 9.5f, 30f })
        {
            for (int q = 0; q < 50; q++)
            {
                var c = new Vector3((float)(rng.NextDouble() * 2 - 1) * 105, 0, (float)(rng.NextDouble() * 2 - 1) * 105); // incl. just outside bounds
                int n = hash.Query(c, radius, pos, buffer);
                var got = buffer.Take(n).OrderBy(x => x).ToArray();
                var expected = active.Where(s => { float dx = pos[s].X - c.X, dz = pos[s].Z - c.Z; return dx * dx + dz * dz <= radius * radius; }).OrderBy(x => x).ToArray();
                AssertThat(got.SequenceEqual(expected)).OverrideFailureMessage($"radius {radius} at {c}").IsTrue();
            }
        }
    }

    [TestCase]
    public void OutOfBoundsPointsClampToEdgeCellsAndAreStillFound()
    {
        var pos = new[] { new Vector3(500, 0, 500), new Vector3(-500, 0, 0) };
        var hash = new SpatialHash(-50, -50, 50, 50, 4f, 8);
        hash.Rebuild(pos, new[] { 0, 1 }, 2);
        var buf = new int[8];
        AssertThat(hash.Query(new Vector3(500, 0, 500), 1f, pos, buf)).IsEqual(1);
        AssertThat(buf[0]).IsEqual(0);
        AssertThat(hash.CellItems(hash.CellOf(-500, 0)).ToArray()).Contains(1);
    }

    [TestCase]
    public void EmptyAndFullResultBuffer()
    {
        var hash = new SpatialHash(-10, -10, 10, 10, 2f, 16);
        hash.Rebuild(new Vector3[16], Array.Empty<int>(), 0);
        AssertThat(hash.Query(Vector3.Zero, 100f, new Vector3[16], new int[4])).IsEqual(0);

        var pos = new Vector3[16];
        var all = Enumerable.Range(0, 16).ToArray();
        hash.Rebuild(pos, all, 16);
        AssertThat(hash.Query(Vector3.Zero, 1f, pos, new int[5])).IsEqual(5); // stops when the span is full
    }

    [TestCase]
    public void RebuildAndQueryDoNotAllocate()
    {
        var (pos, active) = RandomPoints(2000, 3);
        var hash = new SpatialHash(-100, -100, 100, 100, 4f, 4096);
        var buf = new int[256];
        hash.Rebuild(pos, active, active.Length);
        hash.Query(Vector3.Zero, 6f, pos, buf);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            hash.Rebuild(pos, active, active.Length);
            for (int q = 0; q < 100; q++) hash.Query(pos[active[q]], 6f, pos, buf);
        }
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
#pragma warning restore GdUnit0501
}
