namespace Bulwark.Sim.Squads;

using System;
using System.Collections.Generic;
using Bulwark.Sim.Flow;
using Godot;

/// <summary>
/// A* over the 2 m flow grid for NPC squads (F4.5; GDD §5.4: squads use their own nav, not the enemy flow field).
/// 8-neighbour moves without corner cutting, octile heuristic, preallocated buffers (no allocation per query after
/// the first), straight-line string pulling. An unreachable goal returns a path to the nearest reachable cell.
/// </summary>
public sealed class GridPathfinder
{
    private const float Sqrt2 = 1.41421356f;

    private readonly FlowGrid _grid;
    private readonly float[] _g;
    private readonly int[] _parent;
    private readonly int[] _stamp;
    private readonly bool[] _closed;
    private int _query;
    private int[] _heapCell = new int[1024];
    private float[] _heapKey = new float[1024];
    private int _heapCount;
    private readonly List<int> _cells = new(512);

    public GridPathfinder(FlowGrid grid)
    {
        _grid = grid ?? throw new ArgumentNullException(nameof(grid));
        int n = grid.CellCount;
        _g = new float[n];
        _parent = new int[n];
        _stamp = new int[n];
        _closed = new bool[n];
    }

    public FlowGrid Grid => _grid;

    /// <summary>Cells expanded by the last query (stats).</summary>
    public int LastExpanded { get; private set; }

    /// <summary>
    /// Finds a path from <paramref name="from"/> to <paramref name="to"/>; writes world waypoints (XZ, Y = 0) into
    /// <paramref name="waypoints"/> (cleared first), the last one being the goal (or the nearest reachable cell).
    /// Returns false if the start isn't walkable and no walkable neighbour is near.
    /// </summary>
    public bool FindPath(Vector3 from, Vector3 to, Func<int, bool> walkable, List<Vector3> waypoints)
    {
        waypoints.Clear();
        var g = _grid;
        int start = NearestWalkable(g.IndexOf(from.X, from.Z), walkable);
        int goal = g.IndexOf(to.X, to.Z);
        if (start < 0) return false;
        _query++;
        if (_query == int.MaxValue) { Array.Clear(_stamp); _query = 1; }
        _heapCount = 0;
        int gi = goal % g.Width, gj = goal / g.Width;
        Touch(start);
        _g[start] = 0f;
        _parent[start] = -1;
        Push(start, H(start, gi, gj));
        int best = start;
        float bestH = H(start, gi, gj);
        int expanded = 0;
        while (_heapCount > 0)
        {
            int c = Pop();
            if (_closed[c]) continue;
            _closed[c] = true;
            expanded++;
            float h = H(c, gi, gj);
            if (h < bestH) { bestH = h; best = c; }
            if (c == goal) { best = c; break; }
            int ci = c % g.Width, cj = c / g.Width;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ni = ci + di, nj = cj + dj;
                    if ((uint)ni >= (uint)g.Width || (uint)nj >= (uint)g.Depth) continue;
                    int n = nj * g.Width + ni;
                    if (!walkable(n)) continue;
                    if (di != 0 && dj != 0 && (!walkable(cj * g.Width + ni) || !walkable(nj * g.Width + ci))) continue; // no corner cutting
                    Touch(n);
                    if (_closed[n]) continue;
                    float ng = _g[c] + (di != 0 && dj != 0 ? Sqrt2 : 1f);
                    if (ng >= _g[n]) continue;
                    _g[n] = ng;
                    _parent[n] = c;
                    Push(n, ng + H(n, gi, gj));
                }
        }
        LastExpanded = expanded;

        _cells.Clear();
        for (int c = best; c >= 0; c = _parent[c]) _cells.Add(c);
        _cells.Reverse();
        // String pulling: keep a cell only if the straight line from the last kept one to the next would cross a wall.
        int anchor = 0;
        for (int k = 1; k < _cells.Count; k++)
        {
            if (k + 1 < _cells.Count && LineWalkable(_cells[anchor], _cells[k + 1], walkable)) continue;
            waypoints.Add(Centre(_cells[k]));
            anchor = k;
        }
        if (waypoints.Count == 0) waypoints.Add(Centre(best));
        if (best == goal) waypoints[^1] = new Vector3(to.X, 0f, to.Z);
        return true;
    }

    public Vector3 Centre(int cell) => new(_grid.CenterX(cell % _grid.Width), 0f, _grid.CenterZ(cell / _grid.Width));

    /// <summary>
    /// True if every cell the segment between two cell centres touches is walkable (supercover grid traversal: a line
    /// through a cell corner counts both neighbouring cells, so paths never clip wall corners).
    /// </summary>
    public bool LineWalkable(int a, int b, Func<int, bool> walkable)
    {
        int w = _grid.Width;
        int x0 = a % w, y0 = a / w, x1 = b % w, y1 = b / w;
        int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0);
        int sx = x1 > x0 ? 1 : -1, sy = y1 > y0 ? 1 : -1;
        int x = x0, y = y0;
        int n = dx + dy;
        int err = dx - dy;
        dx *= 2;
        dy *= 2;
        for (; n > 0; n--)
        {
            if (err > 0) { x += sx; err -= dy; }
            else if (err < 0) { y += sy; err += dx; }
            else
            {
                // Exactly through a corner: both side cells must be open, then step diagonally.
                if (!walkable(y * w + x + sx) || !walkable((y + sy) * w + x)) return false;
                x += sx; y += sy; err += dx - dy; n--;
            }
            if (!walkable(y * w + x)) return false;
        }
        return true;
    }

    private int NearestWalkable(int cell, Func<int, bool> walkable)
    {
        if (walkable(cell)) return cell;
        var g = _grid;
        int ci = cell % g.Width, cj = cell / g.Width;
        for (int r = 1; r <= 6; r++)
            for (int dj = -r; dj <= r; dj++)
                for (int di = -r; di <= r; di++)
                {
                    if (Math.Abs(di) != r && Math.Abs(dj) != r) continue;
                    int ni = ci + di, nj = cj + dj;
                    if ((uint)ni >= (uint)g.Width || (uint)nj >= (uint)g.Depth) continue;
                    int n = nj * g.Width + ni;
                    if (walkable(n)) return n;
                }
        return -1;
    }

    private float H(int c, int gi, int gj)
    {
        int di = Math.Abs(c % _grid.Width - gi), dj = Math.Abs(c / _grid.Width - gj);
        return Math.Max(di, dj) + (Sqrt2 - 1f) * Math.Min(di, dj);
    }

    private void Touch(int c)
    {
        if (_stamp[c] == _query) return;
        _stamp[c] = _query;
        _g[c] = float.PositiveInfinity;
        _closed[c] = false;
        _parent[c] = -1;
    }

    private void Push(int cell, float key)
    {
        if (_heapCount == _heapCell.Length)
        {
            Array.Resize(ref _heapCell, _heapCount * 2);
            Array.Resize(ref _heapKey, _heapCount * 2);
        }
        int k = _heapCount++;
        while (k > 0)
        {
            int p = (k - 1) >> 1;
            if (_heapKey[p] <= key) break;
            _heapCell[k] = _heapCell[p];
            _heapKey[k] = _heapKey[p];
            k = p;
        }
        _heapCell[k] = cell;
        _heapKey[k] = key;
    }

    private int Pop()
    {
        int top = _heapCell[0];
        int lastCell = _heapCell[--_heapCount];
        float lastKey = _heapKey[_heapCount];
        int k = 0;
        while (true)
        {
            int l = 2 * k + 1;
            if (l >= _heapCount) break;
            int m = l + 1 < _heapCount && _heapKey[l + 1] < _heapKey[l] ? l + 1 : l;
            if (_heapKey[m] >= lastKey) break;
            _heapCell[k] = _heapCell[m];
            _heapKey[k] = _heapKey[m];
            k = m;
        }
        _heapCell[k] = lastCell;
        _heapKey[k] = lastKey;
        return top;
    }
}
