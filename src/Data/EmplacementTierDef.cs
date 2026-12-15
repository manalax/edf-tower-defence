namespace Bulwark.Data;

using Bulwark.Sim.Td;
using Godot;

/// <summary>One tier (I, II or III) of an emplacement (F3.4). Embedded in <see cref="EmplacementDef.Tiers"/>.</summary>
[GlobalClass]
public partial class EmplacementTierDef : Resource
{
    /// <summary>Points to reach this tier from the previous one (0 for tier I).</summary>
    [Export] public int UpgradeCost { get; set; }
    [Export] public float Hp { get; set; } = 1000f;
    [Export] public float KineticArmour { get; set; }
    [Export] public float EnergyArmour { get; set; }

    [ExportGroup("Weapon (turrets)")]
    [Export] public float Range { get; set; }
    [Export] public float FireInterval { get; set; }
    [Export] public float Damage { get; set; }
    [Export] public float ProjectileSpeed { get; set; } = 300f;
    [Export] public float SpreadDegrees { get; set; } = 1f;
    [Export] public float Impulse { get; set; } = 1.5f;

    public EmplacementTier ToTier() => new()
    {
        UpgradeCost = UpgradeCost, Hp = Hp, KineticArmour = KineticArmour, EnergyArmour = EnergyArmour, Range = Range,
        FireInterval = FireInterval, Damage = Damage, ProjectileSpeed = ProjectileSpeed, Spread = Mathf.DegToRad(SpreadDegrees),
        Impulse = Impulse,
    };
}
