namespace Bulwark.Presentation;

using System;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Bins the swarm for the HUD radar (F5.5): enemies within <see cref="Range"/> of the centre, rotated so the viewer's
/// facing is "up" (−y). Sparse contacts become individual dots (kind 0 Skitter-like, 1 ranged, 2 hive guard); where
/// enemies crowd, a density grid over the disc turns into blobs so 2,000 enemies stay readable and cheap to draw.
/// Pure and allocation-free after construction; the GDScript radar only draws what this produces.
/// </summary>
public sealed class RadarSnapshot
{
    public const int DotCap = 400;
    public const int GridSize = 24;

    /// <summary>A grid cell with at least this many enemies is drawn as a blob, not dots.</summary>
    public const int BlobThreshold = 4;

    private readonly int[] _cell = new int[GridSize * GridSize];
    private readonly float[] _cellX = new float[GridSize * GridSize];
    private readonly float[] _cellY = new float[GridSize * GridSize];
    private readonly float[] _rx = new float[EnemySim.DefaultCapacity];
    private readonly float[] _ry = new float[EnemySim.DefaultCapacity];
    private readonly byte[] _kind = new byte[EnemySim.DefaultCapacity];
    private readonly int[] _cellOf = new int[EnemySim.DefaultCapacity];

    public readonly Vector2[] Dots = new Vector2[DotCap];
    public readonly byte[] DotKinds = new byte[DotCap];
    public readonly Vector3[] Blobs = new Vector3[GridSize * GridSize]; // x, y (metres, radar space), weight

    public int DotCount { get; private set; }
    public int BlobCount { get; private set; }

    /// <summary>Enemies inside the range this update.</summary>
    public int InRange { get; private set; }
    public float Range { get; private set; } = 150f;

    /// <summary>Radar-space offset of a world point: x right, y down (forward = −y). <paramref name="yaw"/> is the
    /// viewer's Godot yaw (forward = (−sin, 0, −cos)).</summary>
    public static Vector2 ToRadar(Vector3 centre, float yaw, Vector3 world)
    {
        float dx = world.X - centre.X, dz = world.Z - centre.Z;
        float s = MathF.Sin(yaw), c = MathF.Cos(yaw);
        float right = dx * c - dz * s;     // · (cos, 0, −sin)
        float fwd = -dx * s - dz * c;      // · (−sin, 0, −cos)
        return new Vector2(right, -fwd);
    }

    public void Update(EnemySim enemies, Vector3 centre, float yaw, float range)
    {
        Range = range;
        Array.Clear(_cell);
        Array.Clear(_cellX);
        Array.Clear(_cellY);
        float r2 = range * range;
        float s = MathF.Sin(yaw), c = MathF.Cos(yaw);
        float cellSize = 2f * range / GridSize;
        int n = 0;
        for (int i = 0; i < enemies.Count && n < _rx.Length; i++)
        {
            int slot = enemies.ActiveSlot(i);
            var p = enemies.Position[slot];
            float dx = p.X - centre.X, dz = p.Z - centre.Z;
            if (dx * dx + dz * dz > r2) continue;
            float x = dx * c - dz * s;
            float y = dx * s + dz * c; // = −forward
            int gx = Math.Clamp((int)((x + range) / cellSize), 0, GridSize - 1);
            int gy = Math.Clamp((int)((y + range) / cellSize), 0, GridSize - 1);
            int cell = gy * GridSize + gx;
            _cell[cell]++;
            _cellX[cell] += x;
            _cellY[cell] += y;
            _rx[n] = x;
            _ry[n] = y;
            _cellOf[n] = cell;
            _kind[n] = enemies.GuardTag[slot] != 0 ? (byte)2
                : enemies.Types[enemies.TypeId[slot]].AttackKind == AttackKind.Ranged ? (byte)1 : (byte)0;
            n++;
        }
        InRange = n;

        // Few enough: every enemy is a dot. Otherwise crowded cells become blobs and only sparse cells keep dots.
        bool blobs = n > DotCap;
        int dots = 0, blobCount = 0;
        if (blobs)
        {
            for (int cell = 0; cell < _cell.Length; cell++)
            {
                int k = _cell[cell];
                if (k < BlobThreshold) continue;
                Blobs[blobCount++] = new Vector3(_cellX[cell] / k, _cellY[cell] / k, k);
            }
        }
        for (int i = 0; i < n && dots < DotCap; i++)
        {
            if (blobs && _cell[_cellOf[i]] >= BlobThreshold) continue;
            Dots[dots] = new Vector2(_rx[i], _ry[i]);
            DotKinds[dots] = _kind[i];
            dots++;
        }
        DotCount = dots;
        BlobCount = blobCount;
    }
}
