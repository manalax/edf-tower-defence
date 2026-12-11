namespace Bulwark.Sim.Flow;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>Values of <see cref="FlowFieldSnapshot.Solid"/>.</summary>
public static class CellKind
{
    public const byte Free = 0;

    /// <summary>Static prop: impassable in cost and collision.</summary>
    public const byte Static = 1;

    /// <summary>Blocker (barricade, emplacement footprint): solid for movement, but crossable at its breach
    /// cost in the integration field (GDD §6.5), so a sealed FOB routes enemies into the weakest blocker.</summary>
    public const byte Blocker = 2;
}

/// <summary>
/// Cost inputs for one size class (ARCHITECTURE §5): the static impassable mask, rasterized from level
/// collision at map load (oriented boxes / cylinders, eroded by the class clearance), plus a layer of
/// blockers with breach costs. Slope cost is deferred (GDD §17). Main thread only; the worker sees only the
/// arrays composed by <see cref="ComposeInto"/>.
/// </summary>
public sealed class CostField
{
    /// <summary>GDD §6.5: a blocker costs about a 40 m detour.</summary>
    public const float DefaultBreachCost = 40f;

    private readonly Dictionary<int, Blocker> _blockers = new();

    public CostField(FlowGrid grid)
    {
        Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        Static = new byte[grid.CellCount];
        StaticTop = new float[grid.CellCount];
        Array.Fill(StaticTop, float.NegativeInfinity);
    }

    /// <summary>World Y of the highest static top over each cell (−∞ = none). Enemy projectiles arcing above a
    /// prop's top pass over it (F2.7).</summary>
    public float[] StaticTop { get; }

    public FlowGrid Grid { get; }

    /// <summary>1 = statically impassable.</summary>
    public byte[] Static { get; }

    public int BlockerCount => _blockers.Count;

    public bool HasBlocker(int id) => _blockers.ContainsKey(id);

    /// <summary>
    /// Marks every cell that comes within <paramref name="erode"/> of the box's XZ footprint (conservatively:
    /// the cell centre within erode + half a cell), so an enemy centre in a free cell keeps its clearance
    /// from the prop face despite cell quantization. The box
    /// is <paramref name="size"/> centred on <paramref name="xform"/>'s origin; Y-axis rotation and scale
    /// are honoured exactly, tilted boxes fall back to their world AABB.
    /// </summary>
    public void RasterizeBox(Transform3D xform, Vector3 size, float erode)
    {
        var bx = xform.Basis.X;
        var bz = xform.Basis.Z;
        var worldBox = xform * new Aabb(-size * 0.5f, size);
        if (MathF.Abs(bx.Y) > 1e-3f || MathF.Abs(bz.Y) > 1e-3f)
        {
            RasterizeAabb(worldBox, erode);
            return;
        }
        _top = worldBox.End.Y;

        float lx = MathF.Sqrt(bx.X * bx.X + bx.Z * bx.Z), lz = MathF.Sqrt(bz.X * bz.X + bz.Z * bz.Z);
        float ax = bx.X / lx, az = bx.Z / lx; // footprint X axis (unit, XZ)
        float cx = bz.X / lz, cz = bz.Z / lz; // footprint Z axis
        float ex = size.X * 0.5f * lx, ez = size.Z * 0.5f * lz; // half extents, m
        float ox = xform.Origin.X, oz = xform.Origin.Z;
        float reach = ex * MathF.Abs(ax) + ez * MathF.Abs(cx) + erode;
        float reachZ = ex * MathF.Abs(az) + ez * MathF.Abs(cz) + erode;
        erode += Grid.CellSize * 0.5f;
        reach += Grid.CellSize * 0.5f;
        reachZ += Grid.CellSize * 0.5f;
        float e2 = erode * erode;
        ForCellsIn(ox - reach, oz - reachZ, ox + reach, oz + reachZ, (px, pz) =>
        {
            float dx = px - ox, dz = pz - oz;
            float u = MathF.Max(MathF.Abs(dx * ax + dz * az) - ex, 0f);
            float w = MathF.Max(MathF.Abs(dx * cx + dz * cz) - ez, 0f);
            return u * u + w * w <= e2;
        });
    }

    /// <summary>Marks cells within <paramref name="erode"/> of a vertical cylinder's footprint (same conservative rule).</summary>
    public void RasterizeCircle(float x, float z, float radius, float erode, float top = float.PositiveInfinity)
    {
        _top = top;
        float r = radius + erode + Grid.CellSize * 0.5f, r2 = r * r;
        ForCellsIn(x - r, z - r, x + r, z + r, (px, pz) => (px - x) * (px - x) + (pz - z) * (pz - z) <= r2);
    }

    /// <summary>Marks cells within <paramref name="erode"/> of the box's XZ extent (same conservative rule).</summary>
    public void RasterizeAabb(Aabb box, float erode)
    {
        var a = box.Abs();
        _top = a.End.Y;
        erode += Grid.CellSize * 0.5f;
        float x0 = a.Position.X - erode, z0 = a.Position.Z - erode, x1 = a.End.X + erode, z1 = a.End.Z + erode;
        ForCellsIn(x0, z0, x1, z1, (px, pz) => px >= x0 && px <= x1 && pz >= z0 && pz <= z1);
    }

    /// <summary>Adds or replaces a blocker occupying <paramref name="cells"/> (flat indices).</summary>
    /// <param name="breachCost">Extra route length, m, for crossing one blocker cell.</param>
    public void SetBlocker(int id, int[] cells, float breachCost = DefaultBreachCost)
    {
        if (breachCost < 0f || float.IsNaN(breachCost)) throw new ArgumentOutOfRangeException(nameof(breachCost));
        foreach (int c in cells)
            if ((uint)c >= (uint)Static.Length) throw new ArgumentOutOfRangeException(nameof(cells));
        _blockers[id] = new Blocker((int[])cells.Clone(), breachCost);
    }

    public bool RemoveBlocker(int id) => _blockers.Remove(id);

    /// <summary>Solver inputs: per-cell slowness (1 = open, +breach/cell on blockers, ∞ on statics) and kinds.</summary>
    public void ComposeInto(float[] slowness, byte[] kind)
    {
        int n = Static.Length;
        if (slowness.Length < n || kind.Length < n) throw new ArgumentException("buffers smaller than the grid");
        for (int c = 0; c < n; c++)
        {
            bool s = Static[c] != 0;
            slowness[c] = s ? float.PositiveInfinity : 1f;
            kind[c] = s ? CellKind.Static : CellKind.Free;
        }
        float invCell = Grid.InvCellSize;
        foreach (var b in _blockers.Values)
        {
            foreach (int c in b.Cells)
            {
                if (kind[c] == CellKind.Static) continue;
                kind[c] = CellKind.Blocker;
                slowness[c] = MathF.Max(slowness[c], 1f + b.BreachCost * invCell);
            }
        }
    }

    private void ForCellsIn(float x0, float z0, float x1, float z1, Func<float, float, bool> inside)
    {
        var g = Grid;
        int i0 = g.ColumnOf(x0), i1 = g.ColumnOf(x1), j0 = g.RowOf(z0), j1 = g.RowOf(z1);
        for (int j = j0; j <= j1; j++)
        {
            float pz = g.CenterZ(j);
            for (int i = i0; i <= i1; i++)
                if (inside(g.CenterX(i), pz))
                {
                    int c = g.Index(i, j);
                    Static[c] = 1;
                    if (_top > StaticTop[c]) StaticTop[c] = _top;
                }
        }
    }

    private readonly record struct Blocker(int[] Cells, float BreachCost);

    private float _top = float.PositiveInfinity; // top of the shape being rasterized
}
