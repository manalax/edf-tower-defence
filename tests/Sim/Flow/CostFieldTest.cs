namespace Bulwark.Tests.Sim.Flow;

using System;
using Bulwark.Sim.Flow;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.3: static rasterization (exact rotated boxes, cylinders, AABBs) and blocker composition.</summary>
[TestSuite]
public class CostFieldTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private static readonly FlowGrid Grid = new(-50, -50, 2, 50, 50);

    [TestCase]
    public void RotatedBoxMarksExactlyTheErodedFootprint()
    {
        var cost = new CostField(Grid);
        var xf = new Transform3D(Basis.FromEuler(new Vector3(0, 0.6f, 0)), new Vector3(3, 1, -4));
        var size = new Vector3(14, 6, 4);
        cost.RasterizeBox(xf, size, 0.8f);
        const float erode = 0.8f + 1f; // + half a 2 m cell (conservative rule)
        var inv = xf.AffineInverse();
        int marked = 0;
        for (int j = 0; j < Grid.Depth; j++)
        {
            for (int i = 0; i < Grid.Width; i++)
            {
                // Brute force: distance from the cell centre (in box space, XZ) to the footprint rectangle.
                var l = inv * new Vector3(Grid.CenterX(i), xf.Origin.Y, Grid.CenterZ(j));
                float u = MathF.Max(MathF.Abs(l.X) - size.X / 2, 0), w = MathF.Max(MathF.Abs(l.Z) - size.Z / 2, 0);
                bool expected = u * u + w * w <= erode * erode;
                bool actual = cost.Static[Grid.Index(i, j)] != 0;
                if (MathF.Abs(MathF.Sqrt(u * u + w * w) - erode) < 1e-3f) continue; // exactly on the boundary
                AssertThat(actual).OverrideFailureMessage($"cell {i},{j} expected {expected}").IsEqual(expected);
                if (actual) marked++;
            }
        }
        AssertThat(marked).IsGreater(14); // ≈ (15.6 × 5.6) / 4 cells
    }

    [TestCase]
    public void CylinderAndAabbFallbacks()
    {
        var cost = new CostField(Grid);
        cost.RasterizeCircle(10, 10, 2f, 0.8f);
        AssertThat(cost.Static[Grid.IndexOf(10.5f, 10.5f)]).IsEqual((byte)1);
        AssertThat(cost.Static[Grid.IndexOf(15.5f, 10.5f)]).IsEqual((byte)0);
        cost.RasterizeAabb(new Aabb(new Vector3(-20, 0, -20), new Vector3(4, 3, 2)), 0f);
        AssertThat(cost.Static[Grid.IndexOf(-18.5f, -19.5f)]).IsEqual((byte)1);
        AssertThat(cost.Static[Grid.IndexOf(-21.5f, -19.5f)]).IsEqual((byte)1); // touching cell (conservative)
        AssertThat(cost.Static[Grid.IndexOf(-13f, -19.5f)]).IsEqual((byte)0);
    }

    [TestCase]
    public void BlockersComposeIntoSlownessAndKind()
    {
        var cost = new CostField(Grid);
        cost.Static[0] = 1;
        cost.SetBlocker(7, new[] { 0, 1, 2 }, 40f);
        var slow = new float[Grid.CellCount];
        var kind = new byte[Grid.CellCount];
        cost.ComposeInto(slow, kind);
        AssertThat(kind[0]).IsEqual(CellKind.Static);      // static wins
        AssertThat(float.IsPositiveInfinity(slow[0])).IsTrue();
        AssertThat(kind[1]).IsEqual(CellKind.Blocker);
        AssertThat(slow[1]).IsEqual(21f);                   // 1 + 40 m / 2 m cells
        AssertThat(kind[3]).IsEqual(CellKind.Free);
        AssertThat(slow[3]).IsEqual(1f);
        AssertThat(cost.RemoveBlocker(7)).IsTrue();
        cost.ComposeInto(slow, kind);
        AssertThat(kind[1]).IsEqual(CellKind.Free);
    }
#pragma warning restore GdUnit0501
}
