namespace Bulwark.Sim.World;

using System;
using Godot;

/// <summary>
/// The map's walkable surface as a regular grid of vertex heights (2.5D maps, GDD §9.1).
/// Used by the sim for enemy Y snapping, projectile-vs-ground tests and flow-field slope costs.
/// <para>
/// Vertex (i, j) sits at world XZ = <see cref="OriginX"/> + i·<see cref="Spacing"/>,
/// <see cref="OriginZ"/> + j·<see cref="Spacing"/>. <see cref="Sample"/> interpolates bilinearly
/// between the four surrounding vertices, matching Terrain3D's <c>get_surface_height</c>
/// for the same vertex grid. Positions outside the grid clamp to the nearest edge.
/// </para>
/// Pure C#, immutable after construction, safe to read from worker threads.
/// </summary>
public sealed class HeightField
{
    private readonly float[] _heights;
    private readonly float _invSpacing;

    /// <param name="heights">Row-major heights, <c>heights[j * width + i]</c>, j along +Z. Not copied.</param>
    public HeightField(float originX, float originZ, float spacing, int width, int depth, float[] heights)
    {
        if (!(spacing > 0f)) throw new ArgumentOutOfRangeException(nameof(spacing));
        if (width < 2) throw new ArgumentOutOfRangeException(nameof(width), "Need at least 2 vertices per axis.");
        if (depth < 2) throw new ArgumentOutOfRangeException(nameof(depth), "Need at least 2 vertices per axis.");
        ArgumentNullException.ThrowIfNull(heights);
        if (heights.Length != width * depth)
            throw new ArgumentException($"Expected {width * depth} heights, got {heights.Length}.", nameof(heights));
        for (int k = 0; k < heights.Length; k++)
            if (!float.IsFinite(heights[k]))
                throw new ArgumentException($"Height {k} is not finite (holes are not supported).", nameof(heights));

        OriginX = originX;
        OriginZ = originZ;
        Spacing = spacing;
        Width = width;
        Depth = depth;
        _heights = heights;
        _invSpacing = 1f / spacing;

        float min = float.MaxValue, max = float.MinValue;
        foreach (float h in heights)
        {
            if (h < min) min = h;
            if (h > max) max = h;
        }
        MinHeight = min;
        MaxHeight = max;

        // Steepest edge slope; bilinear surfaces can be up to √2 steeper along diagonals.
        float slope = 0f;
        for (int j = 0; j < depth; j++)
            for (int i = 0; i < width; i++)
            {
                float hh = heights[j * width + i];
                if (i + 1 < width) slope = MathF.Max(slope, MathF.Abs(heights[j * width + i + 1] - hh));
                if (j + 1 < depth) slope = MathF.Max(slope, MathF.Abs(heights[(j + 1) * width + i] - hh));
            }
        _slopeBound = slope / spacing * 1.5f;

        // Coarse max-height tiles: segments entirely above a tile's highest point can skip it.
        _tilesX = (width - 1 + TileCells - 1) / TileCells;
        _tilesZ = (depth - 1 + TileCells - 1) / TileCells;
        _tileMax = new float[_tilesX * _tilesZ];
        for (int tz = 0; tz < _tilesZ; tz++)
            for (int tx = 0; tx < _tilesX; tx++)
            {
                float m = float.MinValue;
                int i1 = Math.Min(width - 1, (tx + 1) * TileCells), j1 = Math.Min(depth - 1, (tz + 1) * TileCells);
                for (int j = tz * TileCells; j <= j1; j++)
                    for (int i = tx * TileCells; i <= i1; i++)
                        m = MathF.Max(m, heights[j * width + i]);
                _tileMax[tz * _tilesX + tx] = m;
            }
    }

    /// <summary>Cells per side of a coarse max-height tile.</summary>
    public const int TileCells = 8;

    /// <summary>Upper bound on |surface gradient| (rise per horizontal metre).</summary>
    private readonly float _slopeBound;

    private readonly float[] _tileMax;
    private readonly int _tilesX;
    private readonly int _tilesZ;

    /// <summary>Highest terrain within the XZ rectangle (conservative: whole tiles).</summary>
    public float MaxHeightIn(float minX, float minZ, float maxX, float maxZ)
    {
        float tileWorld = TileCells * Spacing;
        int tx0 = Math.Clamp((int)MathF.Floor((minX - OriginX) / tileWorld), 0, _tilesX - 1);
        int tx1 = Math.Clamp((int)MathF.Floor((maxX - OriginX) / tileWorld), 0, _tilesX - 1);
        int tz0 = Math.Clamp((int)MathF.Floor((minZ - OriginZ) / tileWorld), 0, _tilesZ - 1);
        int tz1 = Math.Clamp((int)MathF.Floor((maxZ - OriginZ) / tileWorld), 0, _tilesZ - 1);
        float m = float.MinValue;
        for (int tz = tz0; tz <= tz1; tz++)
            for (int tx = tx0; tx <= tx1; tx++)
                m = MathF.Max(m, _tileMax[tz * _tilesX + tx]);
        return m;
    }

    public float OriginX { get; }
    public float OriginZ { get; }
    public float Spacing { get; }

    /// <summary>Vertex count along X.</summary>
    public int Width { get; }

    /// <summary>Vertex count along Z.</summary>
    public int Depth { get; }

    public float MaxX => OriginX + (Width - 1) * Spacing;
    public float MaxZ => OriginZ + (Depth - 1) * Spacing;
    public float MinHeight { get; }
    public float MaxHeight { get; }

    /// <summary>Height of vertex (i, j); indices are clamped to the grid.</summary>
    public float GetVertex(int i, int j)
    {
        i = Math.Clamp(i, 0, Width - 1);
        j = Math.Clamp(j, 0, Depth - 1);
        return _heights[j * Width + i];
    }

    public bool Contains(float x, float z) => x >= OriginX && x <= MaxX && z >= OriginZ && z <= MaxZ;

    /// <summary>Terrain height at world (x, z), bilinearly interpolated.</summary>
    public float Sample(float x, float z)
    {
        float fx = (x - OriginX) * _invSpacing;
        float fz = (z - OriginZ) * _invSpacing;
        fx = Math.Clamp(fx, 0f, Width - 1);
        fz = Math.Clamp(fz, 0f, Depth - 1);

        int i = Math.Min((int)fx, Width - 2);
        int j = Math.Min((int)fz, Depth - 2);
        float tx = fx - i;
        float tz = fz - j;

        int row = j * Width + i;
        float h00 = _heights[row];
        float h10 = _heights[row + 1];
        float h01 = _heights[row + Width];
        float h11 = _heights[row + Width + 1];

        float top = h00 + (h10 - h00) * tx;
        float bottom = h01 + (h11 - h01) * tx;
        return top + (bottom - top) * tz;
    }

    /// <summary>Unnormalised surface gradient (dh/dx, dh/dz) at (x, z), by central differences.</summary>
    public (float Dx, float Dz) Gradient(float x, float z)
    {
        float s = Spacing;
        float dx = (Sample(x + s, z) - Sample(x - s, z)) / (2f * s);
        float dz = (Sample(x, z + s) - Sample(x, z - s)) / (2f * s);
        return (dx, dz);
    }

    /// <summary>Upward unit surface normal at (x, z).</summary>
    public Vector3 Normal(float x, float z)
    {
        var (dx, dz) = Gradient(x, z);
        return new Vector3(-dx, 1f, -dz).Normalized();
    }

    /// <summary>
    /// First point where segment <paramref name="from"/>→<paramref name="to"/> goes below the surface.
    /// Walks the segment in tile-sized chunks and skips any chunk that stays above the highest terrain
    /// in the tiles it covers; chunks that might hit are marched in sub-steps of at most half a cell (so
    /// thin ridges can't be tunnelled), then bisected to ~2 cm. A segment that starts below the surface
    /// hits at its start. Allocation-free.
    /// </summary>
    /// <param name="t">Hit fraction along the segment, 0..1.</param>
    public bool IntersectSegment(Vector3 from, Vector3 to, out float t)
    {
        t = 0f;
        if (from.Y < Sample(from.X, from.Z)) return true;

        var delta = to - from;
        float horizontal = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        int chunks = Math.Max(1, (int)MathF.Ceiling(horizontal / (TileCells * Spacing)));
        for (int c = 0; c < chunks; c++)
        {
            float t0 = (float)c / chunks, t1 = (float)(c + 1) / chunks;
            var a = from + delta * t0;
            var b = from + delta * t1;
            float maxH = MaxHeightIn(MathF.Min(a.X, b.X), MathF.Min(a.Z, b.Z), MathF.Max(a.X, b.X), MathF.Max(a.Z, b.Z));
            if (MathF.Min(a.Y, b.Y) > maxH) continue; // whole chunk is above the terrain here
            if (MarchChunk(from, delta, t0, t1, out t)) return true;
        }
        return false;
    }

    /// <summary>
    /// March of [t0, t1] (point at t0 known to be above the surface). Each step is as long as the
    /// slope bound proves safe (height above ground ÷ how fast the gap can close), but never shorter
    /// than half a cell, so it is never coarser than a fixed half-cell march. The first sample below
    /// the surface is bisected to ~2 cm.
    /// </summary>
    private bool MarchChunk(Vector3 from, Vector3 delta, float t0, float t1, out float t)
    {
        t = 0f;
        float horizontal = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        float minStepT = Spacing * 0.5f / MathF.Max(1e-6f, MathF.Max(horizontal, MathF.Abs(delta.Y)));
        float closeRate = _slopeBound * horizontal + MathF.Max(0f, -delta.Y); // gap closing per unit t

        float tc = t0;
        var pc = from + delta * tc;
        float hc = pc.Y - Sample(pc.X, pc.Z);
        while (tc < t1)
        {
            float stepT = closeRate > 0f ? MathF.Max(minStepT, hc / closeRate) : t1 - tc;
            float tn = MathF.Min(t1, tc + stepT);
            var pn = from + delta * tn;
            float hn = pn.Y - Sample(pn.X, pn.Z);
            if (hn < 0f)
            {
                float lo = tc, hi = tn;
                float segLength = delta.Length();
                while ((hi - lo) * segLength > 0.02f)
                {
                    float mid = (lo + hi) * 0.5f;
                    var m = from + delta * mid;
                    if (m.Y - Sample(m.X, m.Z) >= 0f) lo = mid;
                    else hi = mid;
                }
                t = hi;
                return true;
            }
            tc = tn;
            hc = hn;
        }
        return false;
    }

    /// <summary>Slope at (x, z) in degrees from horizontal.</summary>
    public float SlopeDegrees(float x, float z)
    {
        var (dx, dz) = Gradient(x, z);
        return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * (180f / MathF.PI);
    }
}
