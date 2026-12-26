namespace Bulwark.Presentation;

using System;
using Godot;

/// <summary>
/// Writes one MultiMesh instance record (Transform3D + custom data = 16 floats) in Godot's buffer layout:
/// basis rows interleaved with the origin (Xx Yx Zx Ox, Xy Yy Zy Oy, Xz Yz Zz Oz), then custom RGBA.
/// </summary>
public static class InstanceWriter
{
    public const int StrideWithCustom = 16;

    /// <summary>Rotation about +Y by <paramref name="yaw"/> (Godot: 0 faces −Z), uniformly scaled, at <paramref name="origin"/>.</summary>
    public static void WriteYaw(Span<float> dst, Vector3 origin, float yaw, Vector4 custom, float scale = 1f)
    {
        float c = MathF.Cos(yaw) * scale, s = MathF.Sin(yaw) * scale;
        dst[0] = c; dst[1] = 0f; dst[2] = s; dst[3] = origin.X;
        dst[4] = 0f; dst[5] = scale; dst[6] = 0f; dst[7] = origin.Y;
        dst[8] = -s; dst[9] = 0f; dst[10] = c; dst[11] = origin.Z;
        dst[12] = custom.X; dst[13] = custom.Y; dst[14] = custom.Z; dst[15] = custom.W;
    }

    /// <summary>Shortest-arc interpolation between two angles (radians).</summary>
    /// <summary>Writes a full basis + origin + custom (16 floats, MultiMesh row-major layout).</summary>
    public static void WriteBasis(Span<float> dst, in Basis b, Vector3 origin, Vector4 custom)
    {
        dst[0] = b.X.X; dst[1] = b.Y.X; dst[2] = b.Z.X; dst[3] = origin.X;
        dst[4] = b.X.Y; dst[5] = b.Y.Y; dst[6] = b.Z.Y; dst[7] = origin.Y;
        dst[8] = b.X.Z; dst[9] = b.Y.Z; dst[10] = b.Z.Z; dst[11] = origin.Z;
        dst[12] = custom.X; dst[13] = custom.Y; dst[14] = custom.Z; dst[15] = custom.W;
    }

    public static float LerpAngle(float from, float to, float t)
    {
        float d = MathF.IEEERemainder(to - from, MathF.Tau);
        return from + d * t;
    }

    /// <summary>Stable pseudo-random value in [−1, 1] from an ID (per-instance tint jitter).</summary>
    public static float Jitter(uint id)
    {
        uint h = id * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h >> 8) * (2f / 16777216f) - 1f;
    }
}
