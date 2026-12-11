namespace Bulwark.Sim.Swarm;

using System;
using System.Collections.Generic;

/// <summary>Flow-field / knockback size class (GDD §8.2).</summary>
public enum EnemySizeClass : byte
{
    Small = 0,
    Large = 1,
    Huge = 2,
}

/// <summary>How an enemy attacks its aggro target (F2.6 melee, F2.7 ranged).</summary>
public enum AttackKind : byte
{
    Melee = 0,
    Ranged = 1,
}

/// <summary>Per-type enemy stats (pure copy of an <c>EnemyDef</c>).</summary>
public readonly record struct EnemyStats
{
    public string Id { get; init; }
    public EnemySizeClass SizeClass { get; init; }

    /// <summary>Body radius, m (separation, hits, lock radius).</summary>
    public float Radius { get; init; }

    /// <summary>Body centre height above the ground, m.</summary>
    public float Height { get; init; }

    public float MaxSpeed { get; init; }
    public float Acceleration { get; init; }

    /// <summary>Per-individual speed spread, ± fraction of MaxSpeed.</summary>
    public float SpeedVariance { get; init; }

    public float MaxHp { get; init; }

    /// <summary>Team points awarded on kill (F3.2).</summary>
    public int KillPoints { get; init; }

    /// <summary>Metres travelled per walk cycle; AnimPhase advances distance / StrideLength (F2.2).</summary>
    public float StrideLength { get; init; }

    /// <summary>Neighbours closer than this push each other apart (steering), m (F2.4).</summary>
    public float SeparationRadius { get; init; }

    /// <summary>Separation steering strength relative to the flow direction.</summary>
    public float SeparationWeight { get; init; }

    /// <summary>Fraction of residual body overlap resolved per tick (positional correction), 0..1.</summary>
    public float OverlapPush { get; init; }

    /// <summary>Armour ratings (CombatRules curve, F2.5).</summary>
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }

    /// <summary>Damage a corpse takes before it gibs (F2.5).</summary>
    public float CorpseHp { get; init; }

    /// <summary>Corpse collision radius, m.</summary>
    public float CorpseRadius { get; init; }

    /// <summary>Divides impulses on the corpse.</summary>
    public float CorpseMass { get; init; }

    /// <summary>Corpse height when lying down (pile height per layer), m.</summary>
    public float CorpseThickness { get; init; }

    // ---- Aggro & melee (F2.6, GDD §8.2) ----

    /// <summary>Targets within this distance divert the enemy from the flow field, m.</summary>
    public float AggroRadius { get; init; }

    /// <summary>Leash range = AggroRadius × this.</summary>
    public float LeashFactor { get; init; }

    /// <summary>Target kinds in priority order; <see cref="Bulwark.Sim.Combat.TargetKind.Fob"/> ends the search.</summary>
    public Bulwark.Sim.Combat.TargetKind[]? TargetPriority { get; init; }

    public float MeleeDamage { get; init; }
    public Bulwark.Mech.DamageType MeleeDamageType { get; init; }

    /// <summary>Seconds between bites.</summary>
    public float MeleeInterval { get; init; }

    /// <summary>Seconds into a bite when it lands.</summary>
    public float MeleeWindup { get; init; }

    /// <summary>Gap beyond touching within which bites land, m.</summary>
    public float MeleeReach { get; init; }

    public float MeleeImpulse { get; init; }

    /// <summary>Length of the attack animation clip (bite / spit), s.</summary>
    public float AttackClipSeconds { get; init; }

    public AttackKind AttackKind { get; init; }

    // ---- Ranged (F2.7) ----

    /// <summary>Stops and fires within this distance of its target, m.</summary>
    public float FireRange { get; init; }

    /// <summary>Seconds between shots.</summary>
    public float FireInterval { get; init; }

    /// <summary>Seconds into the attack clip when the projectile leaves.</summary>
    public float FireWindup { get; init; }

    public float ProjectileSpeed { get; init; }

    /// <summary>Gravity on the projectile, m/s² (arc).</summary>
    public float ProjectileGravity { get; init; }

    public float ProjectileDamage { get; init; }
    public Bulwark.Mech.DamageType ProjectileDamageType { get; init; }
    public float ProjectileSplash { get; init; }
    public float ProjectileImpulse { get; init; }

    /// <summary>Random aim cone half-angle, radians.</summary>
    public float AimSpread { get; init; }

    public byte ProjectileVisual { get; init; }
    public float ProjectileLifetime { get; init; }
}

/// <summary>
/// Enemy types indexed by a compact <c>byte TypeId</c> for the SoA sim. Built from the catalog's enemy defs
/// sorted by stable string ID, so indices agree wherever the same content is loaded.
/// </summary>
public sealed class EnemyTypeTable
{
    private readonly EnemyStats[] _types;
    private readonly Dictionary<string, byte> _byId = new();

    public EnemyTypeTable(IEnumerable<EnemyStats> types)
    {
        var list = new List<EnemyStats>(types);
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        if (list.Count > 255) throw new ArgumentException("At most 255 enemy types.");
        _types = list.ToArray();
        for (int i = 0; i < _types.Length; i++) _byId[_types[i].Id] = (byte)i;
    }

    public int Count => _types.Length;

    public ref readonly EnemyStats this[int typeId] => ref _types[typeId];

    public bool TryGetTypeId(string id, out byte typeId) => _byId.TryGetValue(id, out typeId);

    public byte TypeIdOf(string id) =>
        _byId.TryGetValue(id, out var t) ? t : throw new KeyNotFoundException($"No enemy type '{id}'.");
}
