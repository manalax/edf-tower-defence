namespace Bulwark.Tests.Presentation;

using System;
using Bulwark.Presentation;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F4.1: enemy density binning for the Command View heatmap (pure).</summary>
[TestSuite]
public class DensityGridTest
{
    [TestCase]
    public void BinsClampsAndNormalises()
    {
        var g = new DensityGrid(-10f, -10f, 4f, 5, 5); // covers −10..10
        g.Add(-9f, -9f);
        g.Add(-9.5f, -8f);
        g.Add(1f, 1f);
        g.Add(50f, 0f);   // outside: ignored
        g.Add(-10.1f, 0f); // outside
        AssertThat(g.Total).IsEqual(3);
        AssertThat(g.CountAt(0, 0)).IsEqual(2);
        AssertThat(g.CountAt(2, 2)).IsEqual(1);
        AssertThat(g.Max).IsEqual(2);
        AssertThat(g.Level(0, 0)).IsEqual(1f);
        AssertThat(g.Level(2, 2)).IsEqualApprox(MathF.Sqrt(0.5f), 1e-5f);
        g.Bake();
        AssertThat((int)g.Pixels[3]).IsEqual(240);           // max cell: full alpha
        AssertThat((int)g.Pixels[(1 * 5 + 1) * 4 + 3]).IsEqual(0); // empty cell: transparent
        g.Clear();
        AssertThat(g.Total).IsEqual(0);
        AssertThat(g.Max).IsEqual(0);
    }

    [TestCase]
    public void NoAllocationPerUpdate()
    {
        var g = new DensityGrid(0f, 0f, 4f, 64, 64);
        var rng = new Random(1);
        var xs = new float[2000];
        for (int i = 0; i < xs.Length; i++) xs[i] = (float)rng.NextDouble() * 256f;
        void Update()
        {
            g.Clear();
            for (int i = 0; i < xs.Length; i++) g.Add(xs[i], xs[(i * 7) % xs.Length]);
            g.Bake();
        }
        Update();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 10; k++) Update();
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
}
