namespace Bulwark.Presentation;

using System;
using Godot;

/// <summary>
/// Spatial chunk grid for the swarm renderer (F2.2): each chunk gets its own MultiMesh with a tight AABB so
/// Godot frustum-culls whole chunks. Pure maths; positions outside the bounds clamp to edge chunks.
/// </summary>
public sealed class SwarmChunks
{
    public SwarmChunks(float minX, float minZ, float maxX, float maxZ, float chunkSize, float minY, float maxY, float margin)
    {
        if (!(chunkSize > 0f)) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        MinX = minX;
        MinZ = minZ;
        ChunkSize = chunkSize;
        ChunksX = Math.Max(1, (int)MathF.Ceiling((maxX - minX) / chunkSize));
        ChunksZ = Math.Max(1, (int)MathF.Ceiling((maxZ - minZ) / chunkSize));
        MinY = minY;
        MaxY = maxY;
        Margin = margin;
    }

    public float MinX { get; }
    public float MinZ { get; }
    public float ChunkSize { get; }
    public int ChunksX { get; }
    public int ChunksZ { get; }
    public float MinY { get; }
    public float MaxY { get; }

    /// <summary>Extra XZ/Y space around each chunk so meshes straddling a border stay inside the AABB.</summary>
    public float Margin { get; }

    public int Count => ChunksX * ChunksZ;

    public int IndexOf(float x, float z)
    {
        int cx = Math.Clamp((int)MathF.Floor((x - MinX) / ChunkSize), 0, ChunksX - 1);
        int cz = Math.Clamp((int)MathF.Floor((z - MinZ) / ChunkSize), 0, ChunksZ - 1);
        return cz * ChunksX + cx;
    }

    /// <summary>World AABB of a chunk; edge chunks extend outward to cover clamped positions.</summary>
    public Aabb AabbOf(int index)
    {
        int cx = index % ChunksX, cz = index / ChunksX;
        float x0 = MinX + cx * ChunkSize - Margin, z0 = MinZ + cz * ChunkSize - Margin;
        float x1 = MinX + (cx + 1) * ChunkSize + Margin, z1 = MinZ + (cz + 1) * ChunkSize + Margin;
        const float Far = 1e5f;
        if (cx == 0) x0 = -Far;
        if (cz == 0) z0 = -Far;
        if (cx == ChunksX - 1) x1 = Far;
        if (cz == ChunksZ - 1) z1 = Far;
        return new Aabb(new Vector3(x0, MinY - Margin, z0), new Vector3(x1 - x0, MaxY - MinY + 2f * Margin, z1 - z0));
    }
}
