namespace Bulwark.Sim.World;

using System;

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

    /// <summary>Slope at (x, z) in degrees from horizontal.</summary>
    public float SlopeDegrees(float x, float z)
    {
        var (dx, dz) = Gradient(x, z);
        return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * (180f / MathF.PI);
    }
}
