namespace Bulwark.Mech;

using System;
using Godot;

public enum LegType
{
    Biped,
    ReverseJoint,
    Tank,
    Hover,
}

public enum DamageType
{
    Kinetic,
    Energy,
}

/// <summary>Which mech slots a weapon may be mounted in.</summary>
[Flags]
public enum WeaponSlots
{
    None = 0,
    RightArm = 1 << 0,
    LeftArm = 1 << 1,
    Shoulder = 1 << 2,
    Arms = RightArm | LeftArm,
}

/// <summary>Leg part stats (pure copy of a <c>LegsDef</c>). Angles in radians. GDD §3.1/§3.3.</summary>
public readonly record struct LegsStats
{
    public string Id { get; init; }
    public LegType Type { get; init; }

    /// <summary>The legs' own weight (counts toward TotalWeight, not toward load).</summary>
    public float Weight { get; init; }

    /// <summary>Maximum load (body + weapons) the legs carry.</summary>
    public float LoadCapacity { get; init; }

    /// <summary>Knockback resistance (GDD §3.6).</summary>
    public float Stability { get; init; }

    public float MaxSpeed { get; init; }
    public float Acceleration { get; init; }
    public float Deceleration { get; init; }
    public float TurnRate { get; init; }

    /// <summary>0 = cannot jump (tank).</summary>
    public float JumpVelocity { get; init; }

    public float AirControl { get; init; }
    public float MaxSlope { get; init; }
    public float BoostSpeed { get; init; }
    public float BoostAcceleration { get; init; }
    public float BoostDrain { get; init; }
    public float QuickBoostSpeed { get; init; }
    public float QuickBoostCost { get; init; }
    public float QuickBoostCooldown { get; init; }

    /// <summary>0 = no air boost (tank).</summary>
    public float LiftAcceleration { get; init; }

    public float MaxLiftSpeed { get; init; }
    public float LiftDrain { get; init; }

    /// <summary>Can fire heavy shoulder weapons without bracing (tank, GDD §3.3).</summary>
    public bool BraceFree { get; init; }
}

/// <summary>Body (core) part stats. GDD §3.1.</summary>
public readonly record struct BodyStats
{
    public string Id { get; init; }
    public float Weight { get; init; }
    public float AP { get; init; }
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }
    public float EnergyCapacity { get; init; }
    public float EnergyRegen { get; init; }
    public float EnergyRegenDelay { get; init; }

    /// <summary>FCS lock box size as a fraction of screen height.</summary>
    public float LockBoxSize { get; init; }

    /// <summary>FCS lock range, m.</summary>
    public float LockRange { get; init; }

    public int MaxLocks { get; init; }

    /// <summary>First-person camera point relative to the mech origin (GDD §4).</summary>
    public Vector3 HeadCameraOffset { get; init; }
}

/// <summary>Weapon stats. Firing behaviour is implemented in F1.5–F1.7.</summary>
public readonly record struct WeaponStats
{
    public string Id { get; init; }
    public WeaponSlots Slots { get; init; }
    public float Weight { get; init; }
    public DamageType DamageType { get; init; }
    public float Damage { get; init; }

    /// <summary>Knockback, m/s for a unit mass (F2.5).</summary>
    public float Impulse { get; init; }

    /// <summary>Explosion radius, m (0 = none).</summary>
    public float SplashRadius { get; init; }

    public float RoundsPerMinute { get; init; }
    public int MagazineSize { get; init; }
    public float ReloadSeconds { get; init; }
    public float ProjectileSpeed { get; init; }

    /// <summary>Energy per shot for energy weapons (0 = uses the magazine only).</summary>
    public float EnergyPerShot { get; init; }

    public bool LockOn { get; init; }
    public int MaxLocks { get; init; }

    /// <summary>Maximum travel distance, m (projectile lifetime = Range / ProjectileSpeed).</summary>
    public float Range { get; init; }

    /// <summary>Gravity multiplier for the projectile (0 = flat; grenades &gt; 0).</summary>
    public float GravityFactor { get; init; }

    /// <summary>Which projectile visual the renderer uses (0 = player tracer).</summary>
    public byte VisualId { get; init; }

    /// <summary>Seconds per multi-lock for lock-on weapons (FCS, F1.6).</summary>
    public float LockTimePerLock { get; init; }

    /// <summary>Random cone half-angle for each shot, radians (F1.7).</summary>
    public float Spread { get; init; }

    /// <summary>Homing turn rate, rad/s (0 = unguided).</summary>
    public float HomingTurnRate { get; init; }

    /// <summary>Half-angle the salvo fans out at launch, radians.</summary>
    public float LaunchSpread { get; init; }

    /// <summary>Seconds between missiles in one salvo.</summary>
    public float SalvoInterval { get; init; }

    /// <summary>True if shots draw mech energy instead of using a magazine.</summary>
    public bool IsEnergyWeapon => EnergyPerShot > 0f;
}

/// <summary>Global mech tunables shared by every assembly (from <c>data/rules/mech_rules.tres</c>).</summary>
public readonly record struct MechRules
{
    public float Gravity { get; init; }
    public float MaxAimLead { get; init; }
    public float PitchLimit { get; init; }

    /// <summary>The 0.5 in <c>1 − 0.5 × (load / capacity)</c> (GDD §3.2).</summary>
    public float WeightPenalty { get; init; }

    public float RedlineRecoverFraction { get; init; }
}
