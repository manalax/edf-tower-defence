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

    /// <summary>Rotation about +Y by <paramref name="yaw"/> (Godot: 0 faces −Z), at <paramref name="origin"/>.</summary>
    public static void WriteYaw(Span<float> dst, Vector3 origin, float yaw, Vector4 custom)
    {
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        dst[0] = c; dst[1] = 0f; dst[2] = s; dst[3] = origin.X;
        dst[4] = 0f; dst[5] = 1f; dst[6] = 0f; dst[7] = origin.Y;
        dst[8] = -s; dst[9] = 0f; dst[10] = c; dst[11] = origin.Z;
        dst[12] = custom.X; dst[13] = custom.Y; dst[14] = custom.Z; dst[15] = custom.W;
    }

    /// <summary>Shortest-arc interpolation between two angles (radians).</summary>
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
