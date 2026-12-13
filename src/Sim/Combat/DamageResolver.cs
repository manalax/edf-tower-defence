namespace Bulwark.Sim.Combat;

using System;
using Bulwark.Mech;

/// <summary>Who deals or takes damage (GDD §3.6 friendly-fire table).</summary>
public enum CombatantKind : byte
{
    Player = 0,

    /// <summary>NPC squads and emplacements (the players' side).</summary>
    NpcAlly = 1,
    Enemy = 2,

    /// <summary>A dead enemy's body (F2.5): takes damage and knockback until it gibs.</summary>
    Corpse = 3,

    /// <summary>Emplacements and the FOB.</summary>
    Structure = 4,
}

/// <summary>Tunable combat constants (pure copy of <c>CombatRulesDef</c>).</summary>
public readonly record struct CombatRules
{
    /// <summary>Armour curve constant: damage × K / (K + armour).</summary>
    public float ArmourK { get; init; }

    public float PlayerToPlayer { get; init; }
    public float PlayerToNpcAlly { get; init; }
    public float NpcToPlayer { get; init; }
    public float NpcToNpcAlly { get; init; }

    /// <summary>Splash damage at the edge of the radius, as a fraction of the centre (linear falloff).</summary>
    public float SplashMinFraction { get; init; }

    /// <summary>Converts a hit's impulse (m/s per unit mass, as enemies and corpses take it) into mech stability units (F2.8).</summary>
    public float MechImpulseScale { get; init; }

    public static CombatRules Default => new()
    {
        ArmourK = 1000f, PlayerToPlayer = 0.25f, PlayerToNpcAlly = 0.25f, NpcToPlayer = 0f, NpcToNpcAlly = 0f,
        SplashMinFraction = 0.25f, MechImpulseScale = 12f,
    };
}

/// <summary>One hit, before rules and armour.</summary>
public struct DamageEvent
{
    public CombatantKind Attacker;
    public CombatantKind Victim;
    public float Damage;
    public DamageType Type;

    /// <summary>Victim's armour ratings.</summary>
    public float KineticArmour;
    public float EnergyArmour;

    /// <summary>Knockback, m/s for a unit mass.</summary>
    public float Impulse;
}

/// <summary>What the victim actually receives.</summary>
public readonly record struct DamageResult(float Damage, float Impulse);

/// <summary>
/// The single place damage is computed (CLAUDE.md, ARCHITECTURE §7, GDD §3.6): friendly-fire rules, then the
/// armour curve damage × K / (K + armour) for the hit's damage type. Impulse always applies, except to
/// structures. Pure and allocation-free.
/// </summary>
public static class DamageResolver
{
    public static DamageResult Resolve(in DamageEvent e, in CombatRules rules)
    {
        bool friendlyAttacker = e.Attacker is CombatantKind.Player or CombatantKind.NpcAlly;
        bool friendlyVictim = e.Victim is CombatantKind.Player or CombatantKind.NpcAlly or CombatantKind.Structure;

        // Emplacements and the FOB never take friendly fire (no damage, no impulse).
        if (e.Victim == CombatantKind.Structure && friendlyAttacker) return new DamageResult(0f, 0f);

        float scale = 1f;
        if (friendlyAttacker && friendlyVictim)
        {
            scale = (e.Attacker, e.Victim) switch
            {
                (CombatantKind.Player, CombatantKind.Player) => rules.PlayerToPlayer,
                (CombatantKind.Player, CombatantKind.NpcAlly) => rules.PlayerToNpcAlly,
                (CombatantKind.NpcAlly, CombatantKind.Player) => rules.NpcToPlayer,
                _ => rules.NpcToNpcAlly,
            };
        }

        float armour = e.Type == DamageType.Energy ? e.EnergyArmour : e.KineticArmour;
        float damage = MathF.Max(0f, e.Damage) * scale * ArmourFactor(armour, rules.ArmourK);
        float impulse = e.Victim == CombatantKind.Structure ? 0f : e.Impulse;
        return new DamageResult(damage, impulse);
    }

    /// <summary>K / (K + armour): 0 armour = 1, armour K = 0.5, never 0.</summary>
    public static float ArmourFactor(float armour, float k) => k / (k + MathF.Max(0f, armour));

    /// <summary>Splash damage fraction at <paramref name="distance"/> from the centre (1 at the centre).</summary>
    public static float SplashFraction(float distance, float radius, in CombatRules rules)
    {
        if (radius <= 0f || distance > radius) return 0f;
        float u = distance / radius;
        return 1f + (rules.SplashMinFraction - 1f) * u;
    }
}
