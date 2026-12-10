namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Mech;
using Godot;

/// <summary>Leg part (GDD §3.1/§3.3). Angles in degrees here; converted to radians in <see cref="ToStats"/>.</summary>
[GlobalClass]
public partial class LegsDef : DefBase
{
    public override string IdPrefix => "legs.";

    [Export] public LegType Type { get; set; }
    [Export] public float Weight { get; set; }
    [Export] public float LoadCapacity { get; set; }
    [Export] public float Stability { get; set; }

    [ExportGroup("Ground")]
    [Export] public float MaxSpeed { get; set; }
    [Export] public float Acceleration { get; set; }
    [Export] public float Deceleration { get; set; }
    [Export] public float TurnRateDegrees { get; set; }
    [Export] public float MaxSlopeDegrees { get; set; } = 40f;

    [ExportGroup("Air")]
    /// <summary>0 = cannot jump.</summary>
    [Export] public float JumpVelocity { get; set; }
    [Export] public float AirControl { get; set; }

    [ExportGroup("Boost")]
    [Export] public float BoostSpeed { get; set; }
    [Export] public float BoostAcceleration { get; set; }
    [Export] public float BoostDrain { get; set; }
    [Export] public float QuickBoostSpeed { get; set; }
    [Export] public float QuickBoostCost { get; set; }
    [Export] public float QuickBoostCooldown { get; set; }
    /// <summary>0 = no air boost.</summary>
    [Export] public float LiftAcceleration { get; set; }
    [Export] public float MaxLiftSpeed { get; set; }
    [Export] public float LiftDrain { get; set; }

    [ExportGroup("Traits")]
    [Export] public bool BraceFree { get; set; }

    public LegsStats ToStats() => new()
    {
        Id = Id,
        Type = Type,
        Weight = Weight,
        LoadCapacity = LoadCapacity,
        Stability = Stability,
        MaxSpeed = MaxSpeed,
        Acceleration = Acceleration,
        Deceleration = Deceleration,
        TurnRate = Mathf.DegToRad(TurnRateDegrees),
        MaxSlope = Mathf.DegToRad(MaxSlopeDegrees),
        JumpVelocity = JumpVelocity,
        AirControl = AirControl,
        BoostSpeed = BoostSpeed,
        BoostAcceleration = BoostAcceleration,
        BoostDrain = BoostDrain,
        QuickBoostSpeed = QuickBoostSpeed,
        QuickBoostCost = QuickBoostCost,
        QuickBoostCooldown = QuickBoostCooldown,
        LiftAcceleration = LiftAcceleration,
        MaxLiftSpeed = MaxLiftSpeed,
        LiftDrain = LiftDrain,
        BraceFree = BraceFree,
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Weight), Weight);
        Positive(p, nameof(LoadCapacity), LoadCapacity);
        Positive(p, nameof(Stability), Stability);
        Positive(p, nameof(MaxSpeed), MaxSpeed);
        Positive(p, nameof(Acceleration), Acceleration);
        Positive(p, nameof(Deceleration), Deceleration);
        Positive(p, nameof(TurnRateDegrees), TurnRateDegrees);
        Positive(p, nameof(MaxSlopeDegrees), MaxSlopeDegrees);
        NonNegative(p, nameof(JumpVelocity), JumpVelocity);
        if (AirControl is < 0f or > 1f) p.Add($"AirControl must be in 0..1 (is {AirControl}).");
        if (BoostSpeed < MaxSpeed) p.Add("BoostSpeed must be >= MaxSpeed.");
        Positive(p, nameof(BoostAcceleration), BoostAcceleration);
        NonNegative(p, nameof(BoostDrain), BoostDrain);
        NonNegative(p, nameof(QuickBoostSpeed), QuickBoostSpeed);
        NonNegative(p, nameof(QuickBoostCost), QuickBoostCost);
        NonNegative(p, nameof(QuickBoostCooldown), QuickBoostCooldown);
        NonNegative(p, nameof(LiftAcceleration), LiftAcceleration);
        if (LiftAcceleration > 0f) Positive(p, nameof(MaxLiftSpeed), MaxLiftSpeed);
        NonNegative(p, nameof(LiftDrain), LiftDrain);
    }
}
