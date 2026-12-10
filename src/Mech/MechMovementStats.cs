namespace Bulwark.Mech;

using System;

/// <summary>
/// Movement tunables for one mech. Angles are stored in radians.
/// <para>
/// TEMPORARY (F1.1): <see cref="Default"/> is a hard-coded biped. F1.4 derives these values from
/// the mech's parts (<c>MechAssembly</c>, GDD §3.2), including the weight penalty.
/// </para>
/// </summary>
public readonly record struct MechMovementStats
{
    /// <summary>Top ground speed, m/s.</summary>
    public float MaxSpeed { get; init; }

    /// <summary>Horizontal acceleration while there is move input, m/s².</summary>
    public float Acceleration { get; init; }

    /// <summary>Horizontal braking when there is no move input, m/s².</summary>
    public float Deceleration { get; init; }

    /// <summary>Body yaw rate cap, rad/s (GDD §3.4).</summary>
    public float TurnRate { get; init; }

    /// <summary>Upward speed given by a jump, m/s.</summary>
    public float JumpVelocity { get; init; }

    /// <summary>Gravity, m/s² (heavier than Earth's so mechs feel weighty).</summary>
    public float Gravity { get; init; }

    /// <summary>Multiplier on acceleration/braking while airborne (0..1).</summary>
    public float AirControl { get; init; }

    /// <summary>How far the aim (camera) may lead the body's yaw, rad ("slightly", GDD §3.4).</summary>
    public float MaxAimLead { get; init; }

    /// <summary>Aim pitch limit either side of horizontal, rad (±60°, GDD §3.4).</summary>
    public float PitchLimit { get; init; }

    /// <summary>Steepest walkable slope, rad.</summary>
    public float MaxSlope { get; init; }

    /// <summary>Top ground speed while hold-boosting, m/s.</summary>
    public float BoostSpeed { get; init; }

    /// <summary>Horizontal acceleration while hold-boosting, m/s².</summary>
    public float BoostAcceleration { get; init; }

    /// <summary>Energy per second while ground-boosting.</summary>
    public float BoostDrain { get; init; }

    /// <summary>Horizontal speed set by a quick-boost dash, m/s.</summary>
    public float QuickBoostSpeed { get; init; }

    /// <summary>Energy per quick-boost.</summary>
    public float QuickBoostCost { get; init; }

    /// <summary>Seconds between quick-boosts.</summary>
    public float QuickBoostCooldown { get; init; }

    /// <summary>Upward acceleration while boosting in the air (applied on top of gravity), m/s².</summary>
    public float LiftAcceleration { get; init; }

    /// <summary>Boost lift can't push upward speed beyond this, m/s.</summary>
    public float MaxLiftSpeed { get; init; }

    /// <summary>Energy per second while boosting in the air.</summary>
    public float LiftDrain { get; init; }

    /// <summary>Hard-coded biped for 4 m mechs. All values are starting points to tune in playtests.</summary>
    public static MechMovementStats Default { get; } = new()
    {
        MaxSpeed = 9f,
        Acceleration = 12f,
        Deceleration = 16f,
        TurnRate = Deg(150f),
        JumpVelocity = 7f,
        Gravity = 20f,
        AirControl = 0.25f,
        MaxAimLead = Deg(45f),
        PitchLimit = Deg(60f),
        MaxSlope = Deg(40f),
        BoostSpeed = 16f,
        BoostAcceleration = 30f,
        BoostDrain = 300f,
        QuickBoostSpeed = 22f,
        QuickBoostCost = 250f,
        QuickBoostCooldown = 0.35f,
        LiftAcceleration = 32f,
        MaxLiftSpeed = 6f,
        LiftDrain = 350f,
    };

    public static float Deg(float degrees) => degrees * (MathF.PI / 180f);
}
