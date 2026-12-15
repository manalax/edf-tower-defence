namespace Bulwark.Sim.Combat;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>What an enemy's target priority list names (GDD §8.2). <see cref="Fob"/> = keep to the flow field.</summary>
public enum TargetKind : byte
{
    Player = 0,
    Squad = 1,
    Emplacement = 2,
    Fob = 3,

    /// <summary>The FOB's built-in turret (F3.1). No current enemy lists it; it still takes splash.</summary>
    Turret = 4,

    /// <summary>Barricades (F3.4): melee/ranged enemies attack them when they list Blocker; F3.5 adds flow-driven breaching.</summary>
    Blocker = 5,
}

/// <summary>Something enemies can aggro on and melee (mechs now; squads and emplacements later).</summary>
public interface IAggroTarget
{
    /// <summary>Stable, non-zero id while registered.</summary>
    int TargetId { get; }

    TargetKind Kind { get; }

    /// <summary>Feet / base position (the body is a vertical cylinder from here up).</summary>
    Vector3 FeetPosition { get; }

    float BodyRadius { get; }

    float BodyHeight { get; }

    /// <summary>Current velocity (ranged enemies lead their shots, F2.7).</summary>
    Vector3 Velocity { get; }

    bool IsAlive { get; }

    float KineticArmour { get; }

    float EnergyArmour { get; }

    /// <summary>The victim kind for <see cref="DamageResolver"/>.</summary>
    CombatantKind CombatKind { get; }

    /// <summary>Applies resolved damage from an attack arriving from <paramref name="fromDir"/> (unit, attacker → victim).</summary>
    void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId);

    /// <summary>
    /// XZ half extents of an axis-aligned box footprint centred on <see cref="FeetPosition"/>, rounded by
    /// <see cref="BodyRadius"/> (F3.1: the FOB bunker). Zero = a plain vertical cylinder.
    /// </summary>
    Vector2 FootprintHalfExtents => Vector2.Zero;
}

/// <summary>Which aggro target (a landed emplacement) blocks a flow-field cell (F3.5 AttackBlocker).</summary>
public interface IBlockerLookup
{
    /// <summary>Aggro target id of the blocker occupying <paramref name="cellIndex"/>, or 0.</summary>
    int TargetIdAt(int cellIndex);
}

/// <summary>Footprint maths for aggro targets: cylinders and rounded boxes (F3.1).</summary>
public static class AggroGeometry
{
    /// <summary>The point of the footprint's core (box or centre point) nearest to <paramref name="pos"/> in XZ, at the feet height.</summary>
    public static Vector3 NearestCorePoint(Vector3 feet, Vector2 half, Vector3 pos) =>
        new(Math.Clamp(pos.X, feet.X - half.X, feet.X + half.X), feet.Y, Math.Clamp(pos.Z, feet.Z - half.Y, feet.Z + half.Y));

    /// <summary>Horizontal distance from <paramref name="pos"/> to the footprint core (subtract the radius for the surface).</summary>
    public static float CoreDistance(Vector3 feet, Vector2 half, Vector3 pos)
    {
        float dx = MathF.Max(MathF.Abs(pos.X - feet.X) - half.X, 0f);
        float dz = MathF.Max(MathF.Abs(pos.Z - feet.Z) - half.Y, 0f);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// 3D distance from <paramref name="p"/> to a rounded-box (or cylinder) volume of height <paramref name="height"/>:
    /// 0 inside.
    /// </summary>
    public static float DistanceToVolume(Vector3 p, Vector3 feet, Vector2 half, float radius, float height)
    {
        float h = MathF.Max(0f, CoreDistance(feet, half, p) - radius);
        float v = p.Y < feet.Y ? feet.Y - p.Y : p.Y > feet.Y + height ? p.Y - feet.Y - height : 0f;
        return MathF.Sqrt(h * h + v * v);
    }
}

/// <summary>A mech took damage (F2.6): HUD direction arcs/vignette, hit sparks.</summary>
public readonly record struct MechDamaged(int PeerId, float Amount, Vector3 HitPoint, Vector3 FromDirection, float ApAfter);

/// <summary>A mech was knocked down (F2.8): <paramref name="Direction"/> is the push direction.</summary>
public readonly record struct MechKnockedDown(int PeerId, Vector3 Direction, Vector3 Position);

/// <summary>A knocked-down mech is standing again (F2.8).</summary>
public readonly record struct MechGotUp(int PeerId, Vector3 Position);

/// <summary>A mech hit 0 AP and is Downed (F2.9, GDD §3.7).</summary>
public readonly record struct PlayerDowned(int PeerId, Vector3 Position);

/// <summary>A Downed mech is back in action (revive in F6.7; debug repair now).</summary>
public readonly record struct PlayerRevived(int PeerId, Vector3 Position);

/// <summary>
/// Registry of aggro targets (F2.6): a small list scanned by enemy decisions. Mechs register themselves;
/// squads and emplacements will too. Main thread only.
/// </summary>
public sealed class AggroTargets
{
    private readonly List<IAggroTarget> _targets = new();

    public int Count => _targets.Count;

    public IAggroTarget this[int index] => _targets[index];

    public void Add(IAggroTarget target)
    {
        if (!_targets.Contains(target)) _targets.Add(target);
    }

    public bool Remove(IAggroTarget target) => _targets.Remove(target);

    /// <summary>Linear lookup by id (the list is tiny).</summary>
    public IAggroTarget? ById(int id)
    {
        for (int i = 0; i < _targets.Count; i++)
            if (_targets[i].TargetId == id) return _targets[i];
        return null;
    }
}
