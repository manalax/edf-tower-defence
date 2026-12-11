namespace Bulwark.Sim.Flow;

using System;

/// <summary>
/// One solved flow field (ARCHITECTURE §5): cell kinds, the integration field T (route length to the FOB in
/// metres, ∞ = unreachable) and the unit direction field. Written by the worker, then published by
/// <see cref="FlowFieldService"/> on the main thread; read-only while published.
/// </summary>
public sealed class FlowFieldSnapshot
{
    public FlowFieldSnapshot(FlowGrid grid)
    {
        Grid = grid;
        int n = grid.CellCount;
        Kind = new byte[n];
        Distance = new float[n];
        DirX = new float[n];
        DirZ = new float[n];
    }

    public FlowGrid Grid { get; }

    /// <summary><see cref="CellKind"/> per cell.</summary>
    public byte[] Kind { get; }

    /// <summary>Integration field: route length to the goal, m (∞ = unreachable or static).</summary>
    public float[] Distance { get; }

    public float[] DirX { get; }

    public float[] DirZ { get; }

    /// <summary>World Y of the static top per cell (shared with the cost field; immutable per map), or null.</summary>
    public float[]? StaticTop { get; internal set; }

    /// <summary>True if a projectile at (x, y, z) is inside a static prop's column (below its top).</summary>
    public bool BlocksProjectileAt(float x, float y, float z)
    {
        int c = Grid.IndexOf(x, z);
        if (Kind[c] != CellKind.Static) return false;
        return StaticTop is null || y < StaticTop[c];
    }

    /// <summary>Increments per solve (debug/tests).</summary>
    public int Generation { get; internal set; }

    public int ReachableCells { get; internal set; }

    /// <summary>Largest finite distance (heatmap scaling).</summary>
    public float MaxDistance { get; internal set; }

    /// <summary>True if the cell containing (x, z) blocks movement (static or blocker).</summary>
    public bool IsSolidAt(float x, float z) => Kind[Grid.IndexOf(x, z)] != CellKind.Free;

    /// <summary>
    /// Bilinear sample of the direction field at (x, z) (cell centres are the samples). False if the
    /// blended direction is ~zero (goal area, unreachable, or surrounded by solids).
    /// </summary>
    public bool SampleDirection(float x, float z, out float dirX, out float dirZ)
    {
        var g = Grid;
        float u = (x - g.OriginX) * g.InvCellSize - 0.5f;
        float v = (z - g.OriginZ) * g.InvCellSize - 0.5f;
        int i0 = (int)MathF.Floor(u), j0 = (int)MathF.Floor(v);
        float fu = u - i0, fv = v - j0;
        int i1 = Math.Clamp(i0 + 1, 0, g.Width - 1), j1 = Math.Clamp(j0 + 1, 0, g.Depth - 1);
        i0 = Math.Clamp(i0, 0, g.Width - 1);
        j0 = Math.Clamp(j0, 0, g.Depth - 1);
        int a = j0 * g.Width + i0, b = j0 * g.Width + i1, c = j1 * g.Width + i0, d = j1 * g.Width + i1;
        float w00 = (1 - fu) * (1 - fv), w10 = fu * (1 - fv), w01 = (1 - fu) * fv, w11 = fu * fv;
        float sx = DirX[a] * w00 + DirX[b] * w10 + DirX[c] * w01 + DirX[d] * w11;
        float sz = DirZ[a] * w00 + DirZ[b] * w10 + DirZ[c] * w01 + DirZ[d] * w11;
        float len2 = sx * sx + sz * sz;
        if (len2 < 1e-6f)
        {
            dirX = dirZ = 0f;
            return false;
        }
        float inv = 1f / MathF.Sqrt(len2);
        dirX = sx * inv;
        dirZ = sz * inv;
        return true;
    }

    /// <summary>Nearest free cell centre to (x, z) by ring search (≤ <paramref name="maxRings"/> cells).</summary>
    public bool TryNearestFree(float x, float z, int maxRings, out float fx, out float fz)
    {
        var g = Grid;
        int ci = g.ColumnOf(x), cj = g.RowOf(z);
        float best = float.MaxValue;
        fx = x;
        fz = z;
        for (int r = 1; r <= maxRings; r++)
        {
            for (int j = cj - r; j <= cj + r; j++)
            {
                if ((uint)j >= (uint)g.Depth) continue;
                bool edgeRow = j == cj - r || j == cj + r;
                for (int i = ci - r; i <= ci + r; i += edgeRow ? 1 : 2 * r)
                {
                    if ((uint)i >= (uint)g.Width || Kind[j * g.Width + i] != CellKind.Free) continue;
                    float px = g.CenterX(i), pz = g.CenterZ(j);
                    float d2 = (px - x) * (px - x) + (pz - z) * (pz - z);
                    if (d2 < best) { best = d2; fx = px; fz = pz; }
                }
            }
            if (best < float.MaxValue) return true; // any cell in a nearer ring beats the next ring (to within a cell)
        }
        return false;
    }
}
