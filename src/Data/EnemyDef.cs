namespace Bulwark.Data;

using System.Collections.Generic;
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
    /// <summary>Metres travelled per walk cycle.</summary>
    [Export] public float StrideLength { get; set; } = 1.6f;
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
    };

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
        Positive(p, nameof(SeparationRadius), SeparationRadius);
        Positive(p, nameof(SeparationWeight), SeparationWeight);
        if (OverlapPush is < 0f or > 1f) p.Add("OverlapPush must be in 0..1.");
        NonNegative(p, nameof(KineticArmour), KineticArmour);
        NonNegative(p, nameof(EnergyArmour), EnergyArmour);
        Positive(p, nameof(CorpseHp), CorpseHp);
        Positive(p, nameof(CorpseRadius), CorpseRadius);
        Positive(p, nameof(CorpseMass), CorpseMass);
        Positive(p, nameof(CorpseThickness), CorpseThickness);
        if (VatTexture is not null && VatFrames < 1) p.Add("VatFrames must be >= 1 with a VAT texture.");
    }
}
