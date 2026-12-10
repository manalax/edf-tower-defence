namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Mech;
using Godot;

/// <summary>Body (core) part (GDD §3.1).</summary>
[GlobalClass]
public partial class BodyDef : DefBase
{
    public override string IdPrefix => "body.";

    [Export] public float Weight { get; set; }
    [Export] public float AP { get; set; }
    [Export] public float KineticArmour { get; set; }
    [Export] public float EnergyArmour { get; set; }

    [ExportGroup("Energy")]
    [Export] public float EnergyCapacity { get; set; }
    [Export] public float EnergyRegen { get; set; }
    [Export] public float EnergyRegenDelay { get; set; }

    [ExportGroup("FCS")]
    /// <summary>Lock box size as a fraction of screen height.</summary>
    [Export(PropertyHint.Range, "0.05,1,0.01")] public float LockBoxSize { get; set; }
    [Export] public float LockRange { get; set; }
    [Export] public int MaxLocks { get; set; }

    [ExportGroup("Camera")]
    [Export] public Vector3 HeadCameraOffset { get; set; } = new(0f, 3.6f, -0.2f);

    public BodyStats ToStats() => new()
    {
        Id = Id,
        Weight = Weight,
        AP = AP,
        KineticArmour = KineticArmour,
        EnergyArmour = EnergyArmour,
        EnergyCapacity = EnergyCapacity,
        EnergyRegen = EnergyRegen,
        EnergyRegenDelay = EnergyRegenDelay,
        LockBoxSize = LockBoxSize,
        LockRange = LockRange,
        MaxLocks = MaxLocks,
        HeadCameraOffset = HeadCameraOffset,
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Weight), Weight);
        Positive(p, nameof(AP), AP);
        NonNegative(p, nameof(KineticArmour), KineticArmour);
        NonNegative(p, nameof(EnergyArmour), EnergyArmour);
        Positive(p, nameof(EnergyCapacity), EnergyCapacity);
        Positive(p, nameof(EnergyRegen), EnergyRegen);
        NonNegative(p, nameof(EnergyRegenDelay), EnergyRegenDelay);
        if (LockBoxSize is <= 0f or > 1f) p.Add($"LockBoxSize must be in (0, 1] (is {LockBoxSize}).");
        Positive(p, nameof(LockRange), LockRange);
        if (MaxLocks < 1) p.Add("MaxLocks must be >= 1.");
    }
}
