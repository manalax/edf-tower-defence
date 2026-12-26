namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Mech;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>An enemy type (GDD §8). Swarm instances are SoA rows in <c>EnemySim</c>, never nodes.</summary>
[GlobalClass]
public partial class EnemyDef : DefBase
{
    public override string IdPrefix => "enemy.";

    [Export] public EnemySizeClass SizeClass { get; set; }

    [ExportGroup("Body")]
    /// <summary>Body radius, m.</summary>
    [Export] public float Radius { get; set; } = 0.8f;
    /// <summary>Body centre height above the ground, m.</summary>
    [Export] public float Height { get; set; } = 0.9f;
    [Export] public float MaxHp { get; set; } = 60f;
    /// <summary>Armour ratings: damage × K / (K + armour) per damage type (CombatRules).</summary>
    [Export] public float KineticArmour { get; set; }
    [Export] public float EnergyArmour { get; set; }

    [ExportGroup("Movement")]
    [Export] public float MaxSpeed { get; set; } = 7f;
    [Export] public float Acceleration { get; set; } = 20f;
    /// <summary>Per-individual speed spread, ± fraction.</summary>
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float SpeedVariance { get; set; } = 0.1f;

    [ExportGroup("Crowding")]
    /// <summary>Neighbours closer than this steer apart, m (≈ 2 × diameter).</summary>
    [Export] public float SeparationRadius { get; set; } = 3.0f;
    /// <summary>Separation steering strength relative to the flow direction.</summary>
    [Export] public float SeparationWeight { get; set; } = 2.0f;
    /// <summary>Fraction of residual body overlap resolved per tick.</summary>
    [Export(PropertyHint.Range, "0,1,0.05")] public float OverlapPush { get; set; } = 0.8f;

    [ExportGroup("Aggro & melee")]
    [Export] public float AggroRadius { get; set; } = 25f;
    /// <summary>Leash range = AggroRadius × this.</summary>
    [Export] public float LeashFactor { get; set; } = 1.5f;
    /// <summary>Comma-separated priority: Player, Squad, Emplacement, Fob ("Fob" alone = never diverts).</summary>
    [Export] public string TargetPriority { get; set; } = "Player,Squad,Emplacement,Fob";
    [Export] public float MeleeDamage { get; set; } = 90f;
    [Export] public DamageType MeleeDamageType { get; set; }
    [Export] public float MeleeInterval { get; set; } = 1f;
    [Export] public float MeleeWindup { get; set; } = 0.25f;
    [Export] public float MeleeReach { get; set; } = 1.0f;
    [Export] public float MeleeImpulse { get; set; }
    [Export] public float AttackClipSeconds { get; set; } = 0.4f;

    [ExportGroup("Ranged (F2.7)")]
    [Export] public AttackKind AttackKind { get; set; }
    /// <summary>Stops and fires within this distance of its target, m.</summary>
    [Export] public float FireRange { get; set; } = 35f;
    [Export] public float FireInterval { get; set; } = 2.5f;
    /// <summary>Seconds into the attack clip when the projectile leaves.</summary>
    [Export] public float FireWindup { get; set; } = 0.3f;
    [Export] public float ProjectileSpeed { get; set; } = 40f;
    /// <summary>Gravity on the projectile, m/s² (higher = more visible arc).</summary>
    [Export] public float ProjectileGravity { get; set; } = 20f;
    [Export] public float ProjectileDamage { get; set; } = 150f;
    [Export] public DamageType ProjectileDamageType { get; set; } = DamageType.Energy;
    [Export] public float ProjectileSplash { get; set; } = 1.5f;
    [Export] public float ProjectileImpulse { get; set; } = 2f;
    [Export] public float AimSpreadDegrees { get; set; } = 2.5f;
    [Export(PropertyHint.Range, "0,255,1")] public int ProjectileVisual { get; set; }
    [Export] public float ProjectileLifetime { get; set; } = 4f;

    [ExportGroup("Corpse")]
    /// <summary>Damage a corpse takes before it bursts into gore.</summary>
    [Export] public float CorpseHp { get; set; } = 90f;
    [Export] public float CorpseRadius { get; set; } = 0.8f;
    /// <summary>Divides knockback impulses.</summary>
    [Export] public float CorpseMass { get; set; } = 1f;
    /// <summary>Height of the body lying down (pile height per layer), m.</summary>
    [Export] public float CorpseThickness { get; set; } = 0.5f;
    /// <summary>Dead pose (one-frame VAT) for the corpse renderer.</summary>
    [Export] public Texture2D? DeadVatTexture { get; set; }

    [ExportGroup("Visual")]
    /// <summary>Rest-pose mesh for the swarm renderer (UV2.x = vertex index for the VAT).</summary>
    [Export] public Mesh? VisualMesh { get; set; }
    /// <summary>Baked walk VAT (see scripts/tools/bake_skitter_vat.gd).</summary>
    [Export] public Texture2D? VatTexture { get; set; }
    [Export] public int VatFrames { get; set; } = 24;
    /// <summary>Bite clip frames appended to the VAT (F2.6; 0 = none).</summary>
    [Export] public int AttackFrames { get; set; } = 12;
    /// <summary>Metres travelled per walk cycle.</summary>
    [Export] public float StrideLength { get; set; } = 1.6f;
    /// <summary>
    /// Uniform scale applied to the baked mesh by the swarm and corpse renderers (the art is baked at 1×).
    /// Keep the body dimensions (Radius, Height, corpse size, stride, separation) in step with it.
    /// </summary>
    [Export] public float ModelScale { get; set; } = 1f;
    [Export] public Color EyeColor { get; set; } = new(1f, 0.5f, 0.15f);

    [ExportGroup("Economy")]
    [Export] public int KillPoints { get; set; } = 1;

    public EnemyStats ToStats() => new()
    {
        Id = Id,
        SizeClass = SizeClass,
        Radius = Radius,
        Height = Height,
        MaxSpeed = MaxSpeed,
        Acceleration = Acceleration,
        SpeedVariance = SpeedVariance,
        MaxHp = MaxHp,
        KillPoints = KillPoints,
        StrideLength = StrideLength,
        SeparationRadius = SeparationRadius,
        SeparationWeight = SeparationWeight,
        OverlapPush = OverlapPush,
        KineticArmour = KineticArmour,
        EnergyArmour = EnergyArmour,
        CorpseHp = CorpseHp,
        CorpseRadius = CorpseRadius,
        CorpseMass = CorpseMass,
        CorpseThickness = CorpseThickness,
        AggroRadius = AggroRadius,
        LeashFactor = LeashFactor,
        TargetPriority = ParsePriority(TargetPriority, out _),
        MeleeDamage = MeleeDamage,
        MeleeDamageType = MeleeDamageType,
        MeleeInterval = MeleeInterval,
        MeleeWindup = MeleeWindup,
        MeleeReach = MeleeReach,
        MeleeImpulse = MeleeImpulse,
        AttackClipSeconds = AttackClipSeconds,
        AttackKind = AttackKind,
        FireRange = FireRange,
        FireInterval = FireInterval,
        FireWindup = FireWindup,
        ProjectileSpeed = ProjectileSpeed,
        ProjectileGravity = ProjectileGravity,
        ProjectileDamage = ProjectileDamage,
        ProjectileDamageType = ProjectileDamageType,
        ProjectileSplash = ProjectileSplash,
        ProjectileImpulse = ProjectileImpulse,
        AimSpread = Mathf.DegToRad(AimSpreadDegrees),
        ProjectileVisual = (byte)ProjectileVisual,
        ProjectileLifetime = ProjectileLifetime,
    };

    /// <summary>Parses "Player,Squad,..." (case-insensitive); unknown names are reported.</summary>
    public static Bulwark.Sim.Combat.TargetKind[] ParsePriority(string text, out string? error)
    {
        error = null;
        var list = new List<Bulwark.Sim.Combat.TargetKind>();
        foreach (var raw in (text ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries))
        {
            if (System.Enum.TryParse<Bulwark.Sim.Combat.TargetKind>(raw, true, out var kind)) list.Add(kind);
            else error = $"Unknown target kind '{raw}'.";
        }
        return list.ToArray();
    }

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Radius), Radius);
        NonNegative(p, nameof(Height), Height);
        Positive(p, nameof(MaxHp), MaxHp);
        Positive(p, nameof(MaxSpeed), MaxSpeed);
        Positive(p, nameof(Acceleration), Acceleration);
        if (SpeedVariance is < 0f or > 0.5f) p.Add("SpeedVariance must be in 0..0.5.");
        if (KillPoints < 0) p.Add("KillPoints must be >= 0.");
        Positive(p, nameof(StrideLength), StrideLength);
        Positive(p, nameof(ModelScale), ModelScale);
        Positive(p, nameof(SeparationRadius), SeparationRadius);
        Positive(p, nameof(SeparationWeight), SeparationWeight);
        if (OverlapPush is < 0f or > 1f) p.Add("OverlapPush must be in 0..1.");
        NonNegative(p, nameof(KineticArmour), KineticArmour);
        NonNegative(p, nameof(EnergyArmour), EnergyArmour);
        Positive(p, nameof(CorpseHp), CorpseHp);
        Positive(p, nameof(CorpseRadius), CorpseRadius);
        Positive(p, nameof(CorpseMass), CorpseMass);
        Positive(p, nameof(CorpseThickness), CorpseThickness);
        NonNegative(p, nameof(AggroRadius), AggroRadius);
        if (LeashFactor < 1f) p.Add("LeashFactor must be >= 1.");
        ParsePriority(TargetPriority, out var priorityError);
        if (priorityError is not null) p.Add(priorityError);
        NonNegative(p, nameof(MeleeDamage), MeleeDamage);
        Positive(p, nameof(MeleeInterval), MeleeInterval);
        if (MeleeWindup < 0f || MeleeWindup > MeleeInterval) p.Add("MeleeWindup must be in 0..MeleeInterval.");
        NonNegative(p, nameof(MeleeReach), MeleeReach);
        NonNegative(p, nameof(MeleeImpulse), MeleeImpulse);
        Positive(p, nameof(AttackClipSeconds), AttackClipSeconds);
        if (AttackKind == AttackKind.Ranged)
        {
            Positive(p, nameof(FireRange), FireRange);
            Positive(p, nameof(FireInterval), FireInterval);
            if (FireWindup < 0f || FireWindup > FireInterval) p.Add("FireWindup must be in 0..FireInterval.");
            Positive(p, nameof(ProjectileSpeed), ProjectileSpeed);
            NonNegative(p, nameof(ProjectileGravity), ProjectileGravity);
            NonNegative(p, nameof(ProjectileDamage), ProjectileDamage);
            NonNegative(p, nameof(ProjectileSplash), ProjectileSplash);
            NonNegative(p, nameof(AimSpreadDegrees), AimSpreadDegrees);
            Positive(p, nameof(ProjectileLifetime), ProjectileLifetime);
        }
        if (VatTexture is not null && VatFrames < 1) p.Add("VatFrames must be >= 1 with a VAT texture.");
    }
}
