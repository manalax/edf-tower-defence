namespace Bulwark.Sim.Swarm;

using System;
using Godot;

/// <summary>
/// Uniform XZ grid over the map for neighbour and hit queries on the swarm (ARCHITECTURE §4.2):
/// rebuilt every tick by a counting sort into flat arrays (cell start offsets + slot list), so there is
/// no per-cell list and no allocation. Positions outside the bounds clamp to the edge cells.
/// Queries filter by exact XZ distance (the map is 2.5D).
/// </summary>
public sealed class SpatialHash
{
    private readonly int[] _cellStart;   // cells + 1 offsets into _items
    private readonly int[] _cursor;      // per-cell counts, then write cursors
    private readonly int[] _items;       // slots ordered by cell
    private readonly int[] _cellOfEntry; // scratch: cell of the k-th active entry
    private readonly float[] _itemX;     // positions in item order (cache-friendly neighbour scans)
    private readonly float[] _itemZ;

    public SpatialHash(float minX, float minZ, float maxX, float maxZ, float cellSize, int capacity)
    {
        if (!(cellSize > 0f)) throw new ArgumentOutOfRangeException(nameof(cellSize));
        if (!(maxX > minX) || !(maxZ > minZ)) throw new ArgumentException("Empty bounds.");
        MinX = minX;
        MinZ = minZ;
        CellSize = cellSize;
        CellsX = Math.Max(1, (int)MathF.Ceiling((maxX - minX) / cellSize));
        CellsZ = Math.Max(1, (int)MathF.Ceiling((maxZ - minZ) / cellSize));
        _cellStart = new int[CellsX * CellsZ + 1];
        _cursor = new int[CellsX * CellsZ];
        _items = new int[capacity];
        _cellOfEntry = new int[capacity];
        _itemX = new float[capacity];
        _itemZ = new float[capacity];
    }

    public float MinX { get; }
    public float MinZ { get; }
    public float CellSize { get; }
    public int CellsX { get; }
    public int CellsZ { get; }
    public int CellCount => CellsX * CellsZ;

    /// <summary>Entries indexed by the last rebuild.</summary>
    public int Count { get; private set; }

    public int CellX(float x) => Math.Clamp((int)MathF.Floor((x - MinX) / CellSize), 0, CellsX - 1);

    public int CellZ(float z) => Math.Clamp((int)MathF.Floor((z - MinZ) / CellSize), 0, CellsZ - 1);

    public int CellOf(float x, float z) => CellZ(z) * CellsX + CellX(x);

    /// <summary>Re-indexes the given live slots by their positions (two passes, counting sort).</summary>
    public void Rebuild(Vector3[] positions, int[] activeSlots, int count)
    {
        if (count > _items.Length) throw new ArgumentOutOfRangeException(nameof(count));
        Array.Clear(_cursor);
        for (int k = 0; k < count; k++)
        {
            var p = positions[activeSlots[k]];
            int c = CellOf(p.X, p.Z);
            _cellOfEntry[k] = c;
            _cursor[c]++;
        }
        int sum = 0;
        for (int c = 0; c < _cursor.Length; c++)
        {
            _cellStart[c] = sum;
            sum += _cursor[c];
            _cursor[c] = _cellStart[c];
        }
        _cellStart[_cursor.Length] = sum;
        for (int k = 0; k < count; k++)
        {
            int at = _cursor[_cellOfEntry[k]]++;
            int slot = activeSlots[k];
            _items[at] = slot;
            _itemX[at] = positions[slot].X;
            _itemZ[at] = positions[slot].Z;
        }
        Count = count;
    }

    /// <summary>Item index range of one cell (into <see cref="Items"/>, <see cref="ItemX"/>, <see cref="ItemZ"/>).</summary>
    public void CellRange(int cell, out int start, out int end)
    {
        start = _cellStart[cell];
        end = _cellStart[cell + 1];
    }

    /// <summary>All slots, ordered by cell.</summary>
    public int[] Items => _items;

    /// <summary>X of each item at the last rebuild (same order as <see cref="Items"/>).</summary>
    public float[] ItemX => _itemX;

    /// <summary>Z of each item at the last rebuild.</summary>
    public float[] ItemZ => _itemZ;

    /// <summary>Slots in one cell.</summary>
    public ReadOnlySpan<int> CellItems(int cell) => _items.AsSpan(_cellStart[cell], _cellStart[cell + 1] - _cellStart[cell]);

    /// <summary>
    /// Slots within <paramref name="radius"/> (XZ) of <paramref name="center"/>, written into <paramref name="results"/>.
    /// Stops when the span is full.
    /// </summary>
    /// <returns>Number of results written.</returns>
    public int Query(Vector3 center, float radius, Vector3[] positions, Span<int> results)
    {
        int x0 = CellX(center.X - radius), x1 = CellX(center.X + radius);
        int z0 = CellZ(center.Z - radius), z1 = CellZ(center.Z + radius);
        float r2 = radius * radius;
        int n = 0;
        for (int cz = z0; cz <= z1; cz++)
        {
            int row = cz * CellsX;
            for (int cx = x0; cx <= x1; cx++)
            {
                int cell = row + cx;
                for (int i = _cellStart[cell], end = _cellStart[cell + 1]; i < end; i++)
                {
                    int slot = _items[i];
                    var p = positions[slot];
                    float dx = p.X - center.X, dz = p.Z - center.Z;
                    if (dx * dx + dz * dz > r2) continue;
                    if (n == results.Length) return n;
                    results[n++] = slot;
                }
            }
        }
        return n;
    }
}
