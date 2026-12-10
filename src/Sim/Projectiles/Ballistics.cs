namespace Bulwark.Sim.Projectiles;

using System;
using Godot;

/// <summary>Shared projectile maths (pure).</summary>
public static class Ballistics
{
    /// <summary>
    /// Where a projectile fired now from <paramref name="shooter"/> at <paramref name="speed"/> meets a target
    /// moving at constant velocity: smallest positive t with |P + V·t − S| = s·t. Unreachable → current position.
    /// </summary>
    public static Vector3 InterceptPoint(Vector3 shooter, Vector3 targetPos, Vector3 targetVel, float speed)
    {
        var d = targetPos - shooter;
        float a = targetVel.Dot(targetVel) - speed * speed;
        float b = 2f * d.Dot(targetVel);
        float c = d.Dot(d);
        float t;
        if (MathF.Abs(a) < 1e-6f)
        {
            if (MathF.Abs(b) < 1e-6f) return targetPos;
            t = -c / b;
        }
        else
        {
            float disc = b * b - 4f * a * c;
            if (disc < 0f) return targetPos;
            float sq = MathF.Sqrt(disc);
            float t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
            t = t1 > 0f && (t2 <= 0f || t1 < t2) ? t1 : t2;
        }
        return t > 0f ? targetPos + targetVel * t : targetPos;
    }

    /// <summary>Rotates unit vector <paramref name="from"/> toward unit <paramref name="to"/> by at most <paramref name="maxAngle"/> radians.</summary>
    public static Vector3 RotateToward(Vector3 from, Vector3 to, float maxAngle)
    {
        float dot = Math.Clamp(from.Dot(to), -1f, 1f);
        float angle = MathF.Acos(dot);
        if (angle <= maxAngle || angle < 1e-6f) return to;
        // Nearly opposite: pick any perpendicular axis to turn around.
        var axis = from.Cross(to);
        if (axis.LengthSquared() < 1e-12f) axis = MathF.Abs(from.Y) < 0.9f ? from.Cross(Vector3.Up) : from.Cross(Vector3.Right);
        return from.Rotated(axis.Normalized(), maxAngle).Normalized();
    }
}
