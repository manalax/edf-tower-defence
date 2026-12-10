namespace Bulwark.Mech;

using System;
using System.Collections.Generic;

/// <summary>The mech slots (GDD §3.1).</summary>
public enum MechSlot
{
    Legs,
    Body,
    RightArm,
    LeftArm,
    Shoulder,
}

public enum AssemblyProblemKind
{
    /// <summary>Load (body + weapons) exceeds the legs' load capacity: the mech cannot launch.</summary>
    Overweight,

    /// <summary>A weapon is mounted in a slot it doesn't support.</summary>
    WeaponNotAllowedInSlot,
}

public readonly record struct AssemblyProblem(AssemblyProblemKind Kind, MechSlot Slot, string Detail);

/// <summary>The stats GDD §3.2 lists for an assembled mech.</summary>
public readonly record struct DerivedMechStats
{
    public float AP { get; init; }
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }
    public float TotalWeight { get; init; }
    public float LoadWeight { get; init; }
    public float LoadCapacity { get; init; }

    /// <summary>Effective ground top speed, m/s.</summary>
    public float Speed { get; init; }

    /// <summary>Effective hold-boost top speed, m/s.</summary>
    public float BoostThrust { get; init; }

    /// <summary>Effective turn-rate cap, rad/s.</summary>
    public float TurnRate { get; init; }

    public float EnergyCapacity { get; init; }
    public float EnergyRegen { get; init; }
    public float Stability { get; init; }
    public float LockBoxSize { get; init; }
    public float LockRange { get; init; }
    public int MaxLocks { get; init; }
}

/// <summary>
/// A mech built from parts (GDD §3.1–§3.2). Pure: takes part stats, derives everything the sim needs.
/// <para>
/// Load = body + weapons (legs carry everything above them; owner decision 2026-12-10). The weight
/// penalty factor <c>1 − WeightPenalty × (load / capacity)</c> scales ground and boost top speed,
/// both accelerations and the turn rate. Deceleration, quick-boost, jump, lift and energy are not
/// penalised.
/// </para>
/// </summary>
public sealed class MechAssembly
{
    private readonly List<AssemblyProblem> _problems = new();

    private MechAssembly(MechRules rules, LegsStats legs, BodyStats body, WeaponStats? rightArm, WeaponStats? leftArm, WeaponStats? shoulder)
    {
        Rules = rules;
        Legs = legs;
        Body = body;
        RightArm = rightArm;
        LeftArm = leftArm;
        Shoulder = shoulder;
    }

    public MechRules Rules { get; }
    public LegsStats Legs { get; }
    public BodyStats Body { get; }
    public WeaponStats? RightArm { get; }
    public WeaponStats? LeftArm { get; }
    public WeaponStats? Shoulder { get; }

    /// <summary>Body + weapons.</summary>
    public float LoadWeight { get; private set; }

    /// <summary>Every part, legs included.</summary>
    public float TotalWeight { get; private set; }

    public float LoadRatio { get; private set; }

    /// <summary>Mobility multiplier in [1 − WeightPenalty, 1].</summary>
    public float WeightFactor { get; private set; }

    public bool IsOverweight => LoadWeight > Legs.LoadCapacity;

    public IReadOnlyList<AssemblyProblem> Problems => _problems;

    public bool CanLaunch => _problems.Count == 0;

    public DerivedMechStats Derived { get; private set; }

    public MechMovementStats Movement { get; private set; }

    public MechEnergyStats Energy { get; private set; }

    public static MechAssembly Build(in MechRules rules, in LegsStats legs, in BodyStats body,
        WeaponStats? rightArm = null, WeaponStats? leftArm = null, WeaponStats? shoulder = null)
    {
        if (!(legs.LoadCapacity > 0f)) throw new ArgumentException("Legs need a positive load capacity.", nameof(legs));
        var a = new MechAssembly(rules, legs, body, rightArm, leftArm, shoulder);
        a.Compute();
        return a;
    }

    private void Compute()
    {
        LoadWeight = Body.Weight + (RightArm?.Weight ?? 0f) + (LeftArm?.Weight ?? 0f) + (Shoulder?.Weight ?? 0f);
        TotalWeight = LoadWeight + Legs.Weight;
        LoadRatio = LoadWeight / Legs.LoadCapacity;
        WeightFactor = 1f - Rules.WeightPenalty * Math.Clamp(LoadRatio, 0f, 1f);

        if (IsOverweight)
            _problems.Add(new AssemblyProblem(AssemblyProblemKind.Overweight, MechSlot.Legs,
                $"Load {LoadWeight:0} exceeds load capacity {Legs.LoadCapacity:0} of '{Legs.Id}'."));
        CheckSlot(RightArm, WeaponSlots.RightArm, MechSlot.RightArm);
        CheckSlot(LeftArm, WeaponSlots.LeftArm, MechSlot.LeftArm);
        CheckSlot(Shoulder, WeaponSlots.Shoulder, MechSlot.Shoulder);

        float f = WeightFactor;
        Movement = new MechMovementStats
        {
            MaxSpeed = Legs.MaxSpeed * f,
            Acceleration = Legs.Acceleration * f,
            Deceleration = Legs.Deceleration,
            TurnRate = Legs.TurnRate * f,
            JumpVelocity = Legs.JumpVelocity,
            Gravity = Rules.Gravity,
            AirControl = Legs.AirControl,
            MaxAimLead = Rules.MaxAimLead,
            PitchLimit = Rules.PitchLimit,
            MaxSlope = Legs.MaxSlope,
            BoostSpeed = Legs.BoostSpeed * f,
            BoostAcceleration = Legs.BoostAcceleration * f,
            BoostDrain = Legs.BoostDrain,
            QuickBoostSpeed = Legs.QuickBoostSpeed,
            QuickBoostCost = Legs.QuickBoostCost,
            QuickBoostCooldown = Legs.QuickBoostCooldown,
            LiftAcceleration = Legs.LiftAcceleration,
            MaxLiftSpeed = Legs.MaxLiftSpeed,
            LiftDrain = Legs.LiftDrain,
        };
        Energy = new MechEnergyStats
        {
            Capacity = Body.EnergyCapacity,
            Regen = Body.EnergyRegen,
            RegenDelay = Body.EnergyRegenDelay,
            RedlineRecoverFraction = Rules.RedlineRecoverFraction,
        };
        Derived = new DerivedMechStats
        {
            AP = Body.AP,
            KineticArmour = Body.KineticArmour,
            EnergyArmour = Body.EnergyArmour,
            TotalWeight = TotalWeight,
            LoadWeight = LoadWeight,
            LoadCapacity = Legs.LoadCapacity,
            Speed = Movement.MaxSpeed,
            BoostThrust = Movement.BoostSpeed,
            TurnRate = Movement.TurnRate,
            EnergyCapacity = Body.EnergyCapacity,
            EnergyRegen = Body.EnergyRegen,
            Stability = Legs.Stability,
            LockBoxSize = Body.LockBoxSize,
            LockRange = Body.LockRange,
            MaxLocks = Body.MaxLocks,
        };
    }

    private void CheckSlot(WeaponStats? weapon, WeaponSlots required, MechSlot slot)
    {
        if (weapon is { } w && (w.Slots & required) == 0)
            _problems.Add(new AssemblyProblem(AssemblyProblemKind.WeaponNotAllowedInSlot, slot,
                $"'{w.Id}' cannot be mounted in {slot} (allowed: {w.Slots})."));
    }
}

/// <summary>A mech's part IDs. Carried by saves (F7.1) and network messages (M6). Null = empty slot.</summary>
public sealed record MechLoadout(string LegsId, string BodyId, string? RightArmId = null, string? LeftArmId = null, string? ShoulderId = null)
{
    /// <summary>The starter loadout used by the sandbox until the Garage exists.</summary>
    public static MechLoadout Default { get; } =
        new("legs.biped_strider", "body.medium_warden", "weapon.assault_rifle", null, "weapon.multi_missile");
}
