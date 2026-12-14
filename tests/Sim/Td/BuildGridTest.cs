namespace Bulwark.Tests.Sim.Td;

using System.Collections.Generic;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F3.3 AC: placement legality on the build grid (pure).</summary>
[TestSuite]
public class BuildGridTest
{
    /// <summary>
    /// 101×101 m terrain (spacing 1, origin −50): flat for x &lt; 20 and z &lt; −10; a 45° wall rising for x ≥ 20;
    /// a gentle 0.2 slope (11°) rising for z ≥ −10. Build zone: x −40..40, z −40..10.
    /// </summary>
    internal static HeightField Terrain()
    {
        var h = new float[101 * 101];
        for (int j = 0; j < 101; j++)
            for (int i = 0; i < 101; i++)
            {
                float x = i - 50, z = j - 50;
                h[j * 101 + i] = (x >= 20 ? x - 20 : 0f) + (z >= -10 ? 0.2f * (z + 10) : 0f);
            }
        return new HeightField(-50, -50, 1, 101, 101, h);
    }

    internal static readonly Rect2 Zone = new(-40, -40, 80, 50);

    internal sealed class Bodies : IOccupancy
    {
        public readonly List<(float X, float Z, float R)> Circles = new();

        public bool AnyBodyIn(float minX, float minZ, float maxX, float maxZ)
        {
            foreach (var (x, z, r) in Circles)
            {
                float dx = x - Mathf.Clamp(x, minX, maxX), dz = z - Mathf.Clamp(z, minZ, maxZ);
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }
    }

    private static BuildGrid Make(byte[]? statics = null)
    {
        var hf = Terrain();
        var grid = FlowGrid.Over(hf);
        return new BuildGrid(grid, hf, statics ?? new byte[grid.CellCount], new[] { Zone }, BuildRules.Default);
    }

    private static (int I, int J) Cell(BuildGrid g, float x, float z) => (g.Grid.ColumnOf(x), g.Grid.RowOf(z));

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void InsideTheZoneOnFlatGroundIsValid()
    {
        var g = Make();
        var (i, j) = Cell(g, -10, -30);
        var r = g.Validate(i, j, 2, 2, 0, null);
        AssertThat(r.Reason).IsEqual(PlacementReason.Ok);
        AssertThat(r.SizeI).IsEqual(2);
        AssertThat(r.Centre.Y).IsEqualApprox(0f, 1e-4f);
        AssertThat(r.Centre.X).IsEqualApprox(g.Grid.OriginX + (i + 1) * 2f, 1e-4f);
    }

    [TestCase]
    public void OutsideOrStraddlingTheZoneIsRejected()
    {
        var g = Make();
        var (i, j) = Cell(g, 0, 20);
        AssertThat(g.Validate(i, j, 2, 2, 0, null).Reason).IsEqual(PlacementReason.OutsideZone);
        var (i2, j2) = Cell(g, -10, 8); // rows z 8..12: the top row is outside z ≤ 10
        AssertThat(g.Validate(i2, j2, 2, 2, 0, null).Reason).IsEqual(PlacementReason.OutsideZone);
        var (i3, j3) = Cell(g, -10, 6); // rows z 6..10: all centres inside
        AssertThat(g.Validate(i3, j3, 2, 2, 0, null).Reason).IsNotEqual(PlacementReason.OutsideZone);
    }

    [TestCase]
    public void OutOfBoundsIsRejected()
    {
        var g = Make();
        AssertThat(g.Validate(-1, 5, 2, 2, 0, null).Reason).IsEqual(PlacementReason.OutOfBounds);
        AssertThat(g.Validate(g.Grid.Width - 1, 5, 2, 2, 0, null).Reason).IsEqual(PlacementReason.OutOfBounds);
    }

    [TestCase]
    public void StaticCellsBlock()
    {
        var hf = Terrain();
        var fg = FlowGrid.Over(hf);
        var statics = new byte[fg.CellCount];
        var (i, j) = (fg.ColumnOf(-10), fg.RowOf(-30));
        statics[fg.Index(i + 1, j + 1)] = CellKind.Static;
        var g = new BuildGrid(fg, hf, statics, new[] { Zone }, BuildRules.Default);
        AssertThat(g.Validate(i, j, 2, 2, 0, null).Reason).IsEqual(PlacementReason.Blocked);
        AssertThat(g.Validate(i - 2, j, 2, 2, 0, null).Reason).IsEqual(PlacementReason.Ok);
    }

    [TestCase]
    public void StructuresCantOverlapButCanTouch()
    {
        var g = Make();
        var (i, j) = Cell(g, -10, -30);
        var s = g.Place(g.Validate(i, j, 2, 2, 0, null), 0, 0, 1);
        AssertThat(g.Validate(i + 1, j + 1, 2, 2, 0, null).Reason).IsEqual(PlacementReason.Overlap);
        AssertThat(g.Validate(i + 2, j, 2, 2, 0, null).Reason).IsEqual(PlacementReason.Ok);
        AssertThat(g.StructureAt(g.Grid.CenterX(i), g.Grid.CenterZ(j))!.Id).IsEqual(s.Id);
        AssertThat(g.Remove(s.Id)).IsTrue();
        AssertThat(g.Validate(i + 1, j + 1, 2, 2, 0, null).Reason).IsEqual(PlacementReason.Ok);
        AssertThat(g.StructureAt(g.Grid.CenterX(i), g.Grid.CenterZ(j))).IsNull();
    }

    [TestCase]
    public void RotationSwapsTheFootprint()
    {
        var g = Make();
        var (i, j) = Cell(g, -20, -30);
        var r0 = g.Validate(i, j, 1, 4, 0, null);
        var r1 = g.Validate(i, j, 1, 4, 1, null);
        AssertThat(r0.SizeI).IsEqual(1);
        AssertThat(r0.SizeJ).IsEqual(4);
        AssertThat(r1.SizeI).IsEqual(4);
        AssertThat(r1.SizeJ).IsEqual(1);
        var s = g.Place(r1, 1, 1, 1);
        for (int k = 0; k < 4; k++) AssertThat(g.Occupant[g.Grid.Index(i + k, j)]).IsEqual(s.Id);
        AssertThat(g.Occupant[g.Grid.Index(i, j + 1)]).IsEqual(0);
        var (ai, aj) = g.AnchorFor(new Vector3(-20, 0, -30), 4, 1);
        AssertThat(ai).IsEqual(g.Grid.ColumnOf(-24) );
    }

    [TestCase]
    public void SteepGroundIsRejected()
    {
        var g = Make();
        var (i, j) = Cell(g, 24, -30); // on the 45° wall
        AssertThat(g.Validate(i, j, 2, 2, 0, null).Reason).IsEqual(PlacementReason.TooSteep);
    }

    [TestCase]
    public void UnevenGroundIsRejectedButTheSameFootprintTurnedFits()
    {
        var g = Make();
        // On the 11° slope (rising 0.2 per m along +Z): 8 m along Z spans 1.6 m > 1.5; turned, 2 m spans 0.4.
        var (i, j) = Cell(g, -20, -6);
        AssertThat(g.Validate(i, j, 1, 4, 0, null).Reason).IsEqual(PlacementReason.Uneven);
        var ok = g.Validate(i, j, 1, 4, 1, null);
        AssertThat(ok.Reason).IsEqual(PlacementReason.Ok);
        float z0 = g.Grid.OriginZ + j * 2f;
        AssertThat(ok.Centre.Y).IsEqualApprox(0.2f * (z0 + 1f + 10f), 0.05f); // average of the corners
    }

    [TestCase]
    public void BodiesOnTheFootprintBlockIt()
    {
        var g = Make();
        var (i, j) = Cell(g, -10, -30);
        var bodies = new Bodies();
        float minX = g.Grid.OriginX + i * 2f, minZ = g.Grid.OriginZ + j * 2f;
        bodies.Circles.Add((minX - 1.2f, minZ + 1f, 1.6f)); // a mech overlapping the west edge by 0.4 m
        AssertThat(g.Validate(i, j, 2, 2, 0, bodies).Reason).IsEqual(PlacementReason.Occupied);
        bodies.Circles.Clear();
        bodies.Circles.Add((minX - 1.0f, minZ + 1f, 0.8f)); // a Skitter 0.2 m clear of it
        AssertThat(g.Validate(i, j, 2, 2, 0, bodies).Reason).IsEqual(PlacementReason.Ok);
    }
#pragma warning restore GdUnit0501
}
