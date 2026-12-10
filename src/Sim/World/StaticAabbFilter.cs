namespace Bulwark.Sim.World;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Cheap, allocation-free pre-filter for static-prop ray tests: a list of world-space boxes around the
/// static colliders. Only segments that touch a box need the (allocating) physics raycast.
/// Linear scan; fine for tens of props. Swap for a grid if maps grow to hundreds.
/// </summary>
public sealed class StaticAabbFilter
{
    private readonly Aabb[] _boxes;
    // Flat min/max arrays for a cheap bounds-overlap reject before the slab test.
    private readonly float[] _minX, _minY, _minZ, _maxX, _maxY, _maxZ;

    public StaticAabbFilter(IEnumerable<Aabb> boxes)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        _boxes = new List<Aabb>(boxes).ToArray();
        int n = _boxes.Length;
        _minX = new float[n]; _minY = new float[n]; _minZ = new float[n];
        _maxX = new float[n]; _maxY = new float[n]; _maxZ = new float[n];
        for (int i = 0; i < n; i++)
        {
            var b = _boxes[i];
            _minX[i] = b.Position.X; _minY[i] = b.Position.Y; _minZ[i] = b.Position.Z;
            _maxX[i] = b.Position.X + b.Size.X; _maxY[i] = b.Position.Y + b.Size.Y; _maxZ[i] = b.Position.Z + b.Size.Z;
        }
    }

    public int Count => _boxes.Length;

    public bool SegmentMayHit(Vector3 from, Vector3 to)
    {
        float sx0 = MathF.Min(from.X, to.X), sx1 = MathF.Max(from.X, to.X);
        float sy0 = MathF.Min(from.Y, to.Y), sy1 = MathF.Max(from.Y, to.Y);
        float sz0 = MathF.Min(from.Z, to.Z), sz1 = MathF.Max(from.Z, to.Z);
        for (int i = 0; i < _boxes.Length; i++)
        {
            if (sx1 < _minX[i] || sx0 > _maxX[i] || sy1 < _minY[i] || sy0 > _maxY[i] || sz1 < _minZ[i] || sz0 > _maxZ[i])
                continue; // bounds don't overlap: can't hit
            if (SegmentIntersectsAabb(from, to, _boxes[i])) return true;
        }
        return false;
    }

    /// <summary>Slab test for segment vs box.</summary>
    public static bool SegmentIntersectsAabb(Vector3 from, Vector3 to, in Aabb box)
    {
        var min = box.Position;
        var max = box.Position + box.Size;
        var d = to - from;
        float tMin = 0f, tMax = 1f;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = from[axis], dir = d[axis], lo = min[axis], hi = max[axis];
            if (MathF.Abs(dir) < 1e-9f)
            {
                if (o < lo || o > hi) return false;
                continue;
            }
            float inv = 1f / dir;
            float t1 = (lo - o) * inv, t2 = (hi - o) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }
        return true;
    }
}
