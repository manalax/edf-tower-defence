namespace Bulwark.Presentation;

using System;

/// <summary>
/// Enemy density binning for the Command View heatmap (F4.1): counts per XZ cell over a fixed area, then an RGBA8
/// image (red, alpha = √(count / max)). Allocation-free after construction.
/// </summary>
public sealed class DensityGrid
{
    private readonly int[] _counts;

    public DensityGrid(float originX, float originZ, float cellSize, int width, int depth)
    {
        if (cellSize <= 0f || width < 1 || depth < 1) throw new ArgumentOutOfRangeException(nameof(cellSize));
        OriginX = originX;
        OriginZ = originZ;
        CellSize = cellSize;
        Width = width;
        Depth = depth;
        _counts = new int[width * depth];
        Pixels = new byte[width * depth * 4];
    }

    public float OriginX { get; }
    public float OriginZ { get; }
    public float CellSize { get; }
    public int Width { get; }
    public int Depth { get; }

    /// <summary>RGBA8, row-major (z rows), filled by <see cref="Bake"/>.</summary>
    public byte[] Pixels { get; }

    public int Max { get; private set; }

    public int Total { get; private set; }

    public void Clear()
    {
        Array.Clear(_counts);
        Max = 0;
        Total = 0;
    }

    /// <summary>Counts a point; points outside the area are ignored.</summary>
    public void Add(float x, float z)
    {
        int i = (int)MathF.Floor((x - OriginX) / CellSize), j = (int)MathF.Floor((z - OriginZ) / CellSize);
        if ((uint)i >= (uint)Width || (uint)j >= (uint)Depth) return;
        int c = ++_counts[j * Width + i];
        if (c > Max) Max = c;
        Total++;
    }

    public int CountAt(int i, int j) => _counts[j * Width + i];

    /// <summary>Normalised density 0..1 at a cell (√ curve so sparse areas still show).</summary>
    public float Level(int i, int j) => Max > 0 ? MathF.Sqrt(_counts[j * Width + i] / (float)Max) : 0f;

    public void Bake()
    {
        var px = Pixels;
        for (int k = 0; k < _counts.Length; k++)
        {
            int o = k * 4;
            float l = Max > 0 ? MathF.Sqrt(_counts[k] / (float)Max) : 0f;
            px[o] = 255;
            px[o + 1] = (byte)(40 + 120 * l);
            px[o + 2] = 30;
            px[o + 3] = (byte)(l > 0f ? 70 + 170 * l : 0);
        }
    }
}
