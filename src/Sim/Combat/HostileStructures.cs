namespace Bulwark.Sim.Combat;

using Godot;

/// <summary>
/// Enemy-side structures the players' projectiles can hit (F5.3: the Forward Hive). Few (≤ a handful), so the
/// projectile system tests each one directly. Damage arrives already resolved by <see cref="DamageResolver"/>.
/// </summary>
public interface IHostileStructures
{
    int StructureCount { get; }

    bool StructureAlive(int index);

    Vector3 StructureCentre(int index);

    float StructureRadius(int index);

    /// <summary>Index of the structure with lock id <paramref name="targetId"/>, or −1.</summary>
    int StructureOfTargetId(int targetId);

    void DamageStructure(int index, float damage, int attackerId);
}

public static class StructureGeometry
{
    /// <summary>First hit of segment from→to with a sphere, as a fraction of the segment (0..1).</summary>
    public static bool SegmentSphere(Vector3 from, Vector3 to, Vector3 centre, float radius, out float t)
    {
        var d = to - from;
        var m = from - centre;
        float a = d.Dot(d);
        float b = m.Dot(d);
        float c = m.Dot(m) - radius * radius;
        t = 0f;
        if (c <= 0f) return true; // starts inside
        if (a <= 1e-9f || b > 0f) return false;
        float disc = b * b - a * c;
        if (disc < 0f) return false;
        t = (-b - Mathf.Sqrt(disc)) / a;
        return t <= 1f;
    }
}
