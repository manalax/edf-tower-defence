namespace Bulwark.Sim.Flow;

using System;

/// <summary>
/// Integration + direction field solver (ARCHITECTURE §5): the fast marching method (first-order eikonal,
/// 4-neighbour upwind update) from the goal cells over per-cell slowness, so T approximates the true
/// Euclidean route length around obstacles and paths don't snap to 45° lanes. Then the direction field is
/// the normalised negative gradient of T. One instance per service; all buffers preallocated per grid so a
/// re-solve does not allocate. Runs on a worker thread; touches only its own buffers and the output.
/// </summary>
public sealed class FlowSolver
{
    private const byte Far = 0, Trial = 1, Known = 2;

    private readonly FlowGrid _grid;
    private readonly byte[] _state;
    private float[] _heapKey;
    private int[] _heapCell;
    private int _heapCount;

    public FlowSolver(FlowGrid grid)
    {
        _grid = grid ?? throw new ArgumentNullException(nameof(grid));
        int n = grid.CellCount;
        _state = new byte[n];
        _heapKey = new float[n * 2];
        _heapCell = new int[n * 2];
        Slowness = new float[n];
    }

    /// <summary>Input: per-cell slowness (filled by <see cref="CostField.ComposeInto"/>); ∞ = impassable.</summary>
    public float[] Slowness { get; }

    /// <summary>Solves into <paramref name="output"/>; its <see cref="FlowFieldSnapshot.Kind"/> must already
    /// hold the composed kinds. Goal cells = non-solid cells within <paramref name="goalRadius"/>.</summary>
    public void Solve(FlowFieldSnapshot output, float goalX, float goalZ, float goalRadius)
    {
        var g = _grid;
        int w = g.Width, d = g.Depth;
        float h = g.CellSize;
        var T = output.Distance;
        var kind = output.Kind;
        var slow = Slowness;
        Array.Fill(T, float.PositiveInfinity);
        Array.Clear(_state);
        _heapCount = 0;

        // Seed: free cells inside the goal radius (fallback: the nearest free cell to the goal).
        float r2 = goalRadius * goalRadius;
        int seeds = 0, nearest = -1;
        float nearestD2 = float.MaxValue;
        int ri = (int)MathF.Ceiling(goalRadius * g.InvCellSize) + 1;
        int gi = g.ColumnOf(goalX), gj = g.RowOf(goalZ);
        for (int j = Math.Max(0, gj - ri); j <= Math.Min(d - 1, gj + ri); j++)
        {
            for (int i = Math.Max(0, gi - ri); i <= Math.Min(w - 1, gi + ri); i++)
            {
                int c = j * w + i;
                if (kind[c] != CellKind.Free) continue;
                float dx = g.CenterX(i) - goalX, dz = g.CenterZ(j) - goalZ, d2 = dx * dx + dz * dz;
                if (d2 <= r2) { Seed(T, c); seeds++; }
                else if (d2 < nearestD2) { nearestD2 = d2; nearest = c; }
            }
        }
        if (seeds == 0 && nearest >= 0) Seed(T, nearest);

        // March.
        int reachable = 0;
        float maxT = 0f;
        while (_heapCount > 0)
        {
            Pop(out int c, out float key);
            if (_state[c] == Known || key > T[c]) continue; // stale entry (lazy deletion)
            _state[c] = Known;
            reachable++;
            if (T[c] > maxT) maxT = T[c];
            int i = c % w, j = c / w;
            if (i > 0) Relax(T, slow, c - 1, i - 1, j, w, d, h);
            if (i < w - 1) Relax(T, slow, c + 1, i + 1, j, w, d, h);
            if (j > 0) Relax(T, slow, c - w, i, j - 1, w, d, h);
            if (j < d - 1) Relax(T, slow, c + w, i, j + 1, w, d, h);
        }

        // Direction = −∇T (central differences, one-sided next to unreachable/solid neighbours).
        var dirX = output.DirX;
        var dirZ = output.DirZ;
        for (int j = 0; j < d; j++)
        {
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                float t = T[c];
                if (float.IsPositiveInfinity(t) || t == 0f) { dirX[c] = 0f; dirZ[c] = 0f; continue; }
                float gx = Derivative(t, i > 0 ? T[c - 1] : float.PositiveInfinity, i < w - 1 ? T[c + 1] : float.PositiveInfinity);
                float gz = Derivative(t, j > 0 ? T[c - w] : float.PositiveInfinity, j < d - 1 ? T[c + w] : float.PositiveInfinity);
                float len = MathF.Sqrt(gx * gx + gz * gz);
                if (len < 1e-6f) { dirX[c] = 0f; dirZ[c] = 0f; continue; }
                dirX[c] = -gx / len;
                dirZ[c] = -gz / len;
            }
        }
        output.ReachableCells = reachable;
        output.MaxDistance = maxT;
    }

    /// <summary>dT along one axis from the lower/upper neighbours; prefers the steeper descending side.</summary>
    private static float Derivative(float t, float lo, float hi)
    {
        bool hasLo = !float.IsPositiveInfinity(lo), hasHi = !float.IsPositiveInfinity(hi);
        if (hasLo && hasHi) return (hi - lo) * 0.5f;
        if (hasHi) return hi - t;
        if (hasLo) return t - lo;
        return 0f;
    }

    private void Seed(float[] T, int c)
    {
        T[c] = 0f;
        _state[c] = Trial;
        Push(c, 0f);
    }

    private void Relax(float[] T, float[] slow, int c, int i, int j, int w, int d, float h)
    {
        if (_state[c] == Known) return;
        float s = slow[c];
        if (float.IsPositiveInfinity(s)) return;
        float a = MathF.Min(i > 0 && _state[c - 1] == Known ? T[c - 1] : float.PositiveInfinity,
                            i < w - 1 && _state[c + 1] == Known ? T[c + 1] : float.PositiveInfinity);
        float b = MathF.Min(j > 0 && _state[c - w] == Known ? T[c - w] : float.PositiveInfinity,
                            j < d - 1 && _state[c + w] == Known ? T[c + w] : float.PositiveInfinity);
        float f = s * h;
        float t;
        if (float.IsPositiveInfinity(a) || float.IsPositiveInfinity(b) || MathF.Abs(a - b) >= f)
            t = MathF.Min(a, b) + f;
        else
            t = (a + b + MathF.Sqrt(2f * f * f - (a - b) * (a - b))) * 0.5f;
        if (t < T[c])
        {
            T[c] = t;
            _state[c] = Trial;
            Push(c, t);
        }
    }

    // ---- binary min-heap (lazy deletion: a cell may be queued more than once) ----

    private void Push(int cell, float key)
    {
        if (_heapCount == _heapKey.Length)
        {
            Array.Resize(ref _heapKey, _heapKey.Length * 2); // rare: only on unusually many re-queues
            Array.Resize(ref _heapCell, _heapCell.Length * 2);
        }
        int k = _heapCount++;
        while (k > 0)
        {
            int p = (k - 1) >> 1;
            if (_heapKey[p] <= key) break;
            _heapKey[k] = _heapKey[p];
            _heapCell[k] = _heapCell[p];
            k = p;
        }
        _heapKey[k] = key;
        _heapCell[k] = cell;
    }

    private void Pop(out int cell, out float key)
    {
        cell = _heapCell[0];
        key = _heapKey[0];
        int n = --_heapCount;
        if (n == 0) return;
        float lastKey = _heapKey[n];
        int lastCell = _heapCell[n];
        int k = 0;
        while (true)
        {
            int l = 2 * k + 1;
            if (l >= n) break;
            int m = l + 1 < n && _heapKey[l + 1] < _heapKey[l] ? l + 1 : l;
            if (_heapKey[m] >= lastKey) break;
            _heapKey[k] = _heapKey[m];
            _heapCell[k] = _heapCell[m];
            k = m;
        }
        _heapKey[k] = lastKey;
        _heapCell[k] = lastCell;
    }
}
