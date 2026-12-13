namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Td;
using Godot;

/// <summary>The FOB and its built-in light turret (F3.1, GDD §6.1). <c>data/emplacements/fob_default.tres</c>.</summary>
[GlobalClass]
public partial class FobDef : DefBase
{
    public override string IdPrefix => "fob.";

    [ExportGroup("FOB")]
    [Export] public float MaxHp { get; set; } = 20000f;
    [Export] public float KineticArmour { get; set; }
    [Export] public float EnergyArmour { get; set; }
    /// <summary>XZ half size of the bunker footprint, m.</summary>
    [Export] public Vector2 HalfExtents { get; set; } = new(9f, 7f);
    [Export] public float Height { get; set; } = 6f;

    [ExportGroup("Turret")]
    /// <summary>Turret base relative to the FOB origin.</summary>
    [Export] public Vector3 TurretOffset { get; set; } = new(0f, 16f, 0f);
    [Export] public float TurretHp { get; set; } = 3000f;
    [Export] public float TurretRange { get; set; } = 45f;
    [Export] public float TurretFireInterval { get; set; } = 0.25f;
    [Export] public float TurretDamage { get; set; } = 45f;
    [Export] public float TurretProjectileSpeed { get; set; } = 300f;
    [Export] public float TurretSpreadDegrees { get; set; } = 1f;
    [Export] public float TurretImpulse { get; set; } = 1.5f;
    [Export] public float TurretRetargetInterval { get; set; } = 0.2f;
    [Export] public float TurretTurnRateDegrees { get; set; } = 240f;
    [Export] public float TurretRadius { get; set; } = 1.2f;
    [Export] public float TurretHeight { get; set; } = 2f;

    public FobStats ToStats() => new()
    {
        Id = Id,
        MaxHp = MaxHp,
        KineticArmour = KineticArmour,
        EnergyArmour = EnergyArmour,
        HalfExtents = HalfExtents,
        Height = Height,
        TurretOffset = TurretOffset,
        TurretHp = TurretHp,
        TurretRange = TurretRange,
        TurretFireInterval = TurretFireInterval,
        TurretDamage = TurretDamage,
        TurretProjectileSpeed = TurretProjectileSpeed,
        TurretSpread = Mathf.DegToRad(TurretSpreadDegrees),
        TurretImpulse = TurretImpulse,
        TurretRetargetInterval = TurretRetargetInterval,
        TurretTurnRate = Mathf.DegToRad(TurretTurnRateDegrees),
        TurretRadius = TurretRadius,
        TurretHeight = TurretHeight,
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(MaxHp), MaxHp);
        NonNegative(p, nameof(KineticArmour), KineticArmour);
        NonNegative(p, nameof(EnergyArmour), EnergyArmour);
        if (HalfExtents.X < 0f || HalfExtents.Y < 0f) p.Add("HalfExtents must be non-negative.");
        Positive(p, nameof(Height), Height);
        Positive(p, nameof(TurretHp), TurretHp);
        Positive(p, nameof(TurretRange), TurretRange);
        Positive(p, nameof(TurretFireInterval), TurretFireInterval);
        NonNegative(p, nameof(TurretDamage), TurretDamage);
        Positive(p, nameof(TurretProjectileSpeed), TurretProjectileSpeed);
        NonNegative(p, nameof(TurretSpreadDegrees), TurretSpreadDegrees);
        NonNegative(p, nameof(TurretImpulse), TurretImpulse);
        Positive(p, nameof(TurretRetargetInterval), TurretRetargetInterval);
        Positive(p, nameof(TurretTurnRateDegrees), TurretTurnRateDegrees);
        Positive(p, nameof(TurretRadius), TurretRadius);
        Positive(p, nameof(TurretHeight), TurretHeight);
    }
}
