namespace Bulwark.Sim.Flow;

using System;
using Bulwark.Sim.World;

/// <summary>
/// The 2 m flow-field grid over a map's XZ bounds (GDD §9.1, ARCHITECTURE §5); later shared with the build
/// grid (F3.3). Cell (i, j) covers [OriginX + i·CellSize, +CellSize) × [OriginZ + j·CellSize, +CellSize);
/// flat index = j·Width + i.
/// </summary>
public sealed class FlowGrid
{
    public const float DefaultCellSize = 2f;

    public FlowGrid(float originX, float originZ, float cellSize, int width, int depth)
    {
        if (cellSize <= 0f) throw new ArgumentOutOfRangeException(nameof(cellSize));
        if (width <= 0 || depth <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        OriginX = originX;
        OriginZ = originZ;
        CellSize = cellSize;
        Width = width;
        Depth = depth;
        InvCellSize = 1f / cellSize;
    }

    /// <summary>A grid covering the heightfield's XZ extent.</summary>
    public static FlowGrid Over(HeightField hf, float cellSize = DefaultCellSize) =>
        new(hf.OriginX, hf.OriginZ, cellSize,
            Math.Max(1, (int)MathF.Ceiling((hf.MaxX - hf.OriginX) / cellSize)),
            Math.Max(1, (int)MathF.Ceiling((hf.MaxZ - hf.OriginZ) / cellSize)));

    public float OriginX { get; }

    public float OriginZ { get; }

    public float CellSize { get; }

    public float InvCellSize { get; }

    public int Width { get; }

    public int Depth { get; }

    public int CellCount => Width * Depth;

    public float MaxX => OriginX + Width * CellSize;

    public float MaxZ => OriginZ + Depth * CellSize;

    /// <summary>Cell column containing x, clamped to the grid.</summary>
    public int ColumnOf(float x) => Math.Clamp((int)MathF.Floor((x - OriginX) * InvCellSize), 0, Width - 1);

    /// <summary>Cell row containing z, clamped to the grid.</summary>
    public int RowOf(float z) => Math.Clamp((int)MathF.Floor((z - OriginZ) * InvCellSize), 0, Depth - 1);

    /// <summary>Flat index of the cell containing (x, z), clamped to the grid.</summary>
    public int IndexOf(float x, float z) => RowOf(z) * Width + ColumnOf(x);

    public int Index(int i, int j) => j * Width + i;

    public float CenterX(int i) => OriginX + (i + 0.5f) * CellSize;

    public float CenterZ(int j) => OriginZ + (j + 0.5f) * CellSize;
}
