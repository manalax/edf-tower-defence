namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Mech;
using Godot;

/// <summary>Weapon (GDD §3.5). Firing behaviour arrives in F1.5–F1.7.</summary>
[GlobalClass]
public partial class WeaponDef : DefBase
{
    public override string IdPrefix => "weapon.";

    [Export(PropertyHint.Flags, "Right Arm,Left Arm,Shoulder")] public int Slots { get; set; }
    [Export] public float Weight { get; set; }

    [ExportGroup("Damage")]
    [Export] public DamageType DamageType { get; set; }
    [Export] public float Damage { get; set; }
    /// <summary>Knockback, m/s given to a unit-mass body (corpses now; enemies/mechs from F2.8).</summary>
    [Export] public float Impulse { get; set; }
    /// <summary>Explosion radius, m (0 = no splash). Splash is kinetic with linear falloff (CombatRules).</summary>
    [Export] public float SplashRadius { get; set; }

    [ExportGroup("Firing")]
    [Export] public float RoundsPerMinute { get; set; }
    [Export] public int MagazineSize { get; set; }
    [Export] public float ReloadSeconds { get; set; }
    [Export] public float ProjectileSpeed { get; set; }
    /// <summary>Energy per shot (energy weapons); 0 = magazine only.</summary>
    [Export] public float EnergyPerShot { get; set; }
    /// <summary>Maximum travel distance, m.</summary>
    [Export] public float Range { get; set; } = 400f;
    /// <summary>0 = flat trajectory; &gt; 0 = ballistic.</summary>
    [Export] public float GravityFactor { get; set; }
    /// <summary>Projectile visual (0 = player tracer).</summary>
    [Export(PropertyHint.Range, "0,255,1")] public int VisualId { get; set; }

    [ExportGroup("Lock-on")]
    [Export] public bool LockOn { get; set; }
    [Export] public int MaxLocks { get; set; }
    /// <summary>Seconds per multi-lock while targets are in the lock box.</summary>
    [Export] public float LockTimePerLock { get; set; }

    [ExportGroup("Accuracy & guidance")]
    /// <summary>Random cone half-angle per shot, degrees.</summary>
    [Export] public float SpreadDegrees { get; set; }
    /// <summary>Homing turn rate, degrees/s (0 = unguided).</summary>
    [Export] public float HomingTurnRateDegrees { get; set; }
    /// <summary>How far a salvo fans out at launch, degrees.</summary>
    [Export] public float LaunchSpreadDegrees { get; set; }
    /// <summary>Seconds between missiles in a salvo.</summary>
    [Export] public float SalvoInterval { get; set; }

    public WeaponStats ToStats() => new()
    {
        Id = Id,
        Slots = (WeaponSlots)Slots,
        Weight = Weight,
        DamageType = DamageType,
        Damage = Damage,
        Impulse = Impulse,
        SplashRadius = SplashRadius,
        RoundsPerMinute = RoundsPerMinute,
        MagazineSize = MagazineSize,
        ReloadSeconds = ReloadSeconds,
        ProjectileSpeed = ProjectileSpeed,
        EnergyPerShot = EnergyPerShot,
        LockOn = LockOn,
        MaxLocks = MaxLocks,
        Range = Range,
        GravityFactor = GravityFactor,
        VisualId = (byte)VisualId,
        LockTimePerLock = LockTimePerLock,
        Spread = Mathf.DegToRad(SpreadDegrees),
        HomingTurnRate = Mathf.DegToRad(HomingTurnRateDegrees),
        LaunchSpread = Mathf.DegToRad(LaunchSpreadDegrees),
        SalvoInterval = SalvoInterval,
    };

    protected override void ValidateFields(List<string> p)
    {
        NonNegative(p, nameof(Impulse), Impulse);
        NonNegative(p, nameof(SplashRadius), SplashRadius);
        if (((WeaponSlots)Slots & (WeaponSlots.Arms | WeaponSlots.Shoulder)) == 0) p.Add("Slots must allow at least one slot.");
        if ((Slots & ~(int)(WeaponSlots.Arms | WeaponSlots.Shoulder)) != 0) p.Add("Slots has unknown bits.");
        Positive(p, nameof(Weight), Weight);
        Positive(p, nameof(Damage), Damage);
        Positive(p, nameof(RoundsPerMinute), RoundsPerMinute);
        if (MagazineSize < 1 && EnergyPerShot <= 0f) p.Add("A weapon needs a magazine or an energy cost per shot.");
        NonNegative(p, nameof(ReloadSeconds), ReloadSeconds);
        Positive(p, nameof(ProjectileSpeed), ProjectileSpeed);
        NonNegative(p, nameof(EnergyPerShot), EnergyPerShot);
        if (LockOn && MaxLocks < 1) p.Add("Lock-on weapons need MaxLocks >= 1.");
        if (LockOn && !(LockTimePerLock > 0f)) p.Add("Lock-on weapons need LockTimePerLock > 0.");
        if (LockOn && !(HomingTurnRateDegrees > 0f)) p.Add("Lock-on weapons need HomingTurnRateDegrees > 0.");
        if (DamageType == DamageType.Energy && MagazineSize < 1 && !(EnergyPerShot > 0f)) p.Add("Energy weapons without a magazine need EnergyPerShot > 0.");
        if (SpreadDegrees is < 0f or > 45f) p.Add("SpreadDegrees must be in 0..45.");
        NonNegative(p, nameof(HomingTurnRateDegrees), HomingTurnRateDegrees);
        NonNegative(p, nameof(LaunchSpreadDegrees), LaunchSpreadDegrees);
        NonNegative(p, nameof(SalvoInterval), SalvoInterval);
        Positive(p, nameof(Range), Range);
        NonNegative(p, nameof(GravityFactor), GravityFactor);
        if (VisualId is < 0 or > 255) p.Add("VisualId must be 0..255.");
    }
}
