namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Squads;
using Godot;

/// <summary>An NPC squad type (F4.5, GDD §7): members, their body and weapon.</summary>
[GlobalClass]
public partial class SquadDef : DefBase
{
    public override string IdPrefix => "squad.";

    [Export] public int Cost { get; set; } = 350;
    [Export] public int Members { get; set; } = 6;
    [Export] public float MemberHp { get; set; } = 300f;
    [Export] public float KineticArmour { get; set; } = 100f;
    [Export] public float EnergyArmour { get; set; }
    [Export] public float Speed { get; set; } = 6f;
    [Export] public float Radius { get; set; } = 0.4f;
    [Export] public float Height { get; set; } = 1.8f;

    [ExportGroup("Weapon")]
    [Export] public float Range { get; set; } = 40f;
    [Export] public float FireInterval { get; set; } = 0.5f;
    [Export] public float Damage { get; set; } = 25f;
    [Export] public float ProjectileSpeed { get; set; } = 320f;
    [Export] public float SpreadDegrees { get; set; } = 2f;
    [Export] public float Impulse { get; set; } = 1f;

    [ExportGroup("Behaviour")]
    [Export] public float HoldRadius { get; set; } = 15f;
    [Export] public float FormationSpacing { get; set; } = 2.2f;

    public SquadStats ToStats() => new()
    {
        Id = Id, DisplayName = DisplayName, Cost = Cost, Members = Members, MemberHp = MemberHp, KineticArmour = KineticArmour,
        EnergyArmour = EnergyArmour, Speed = Speed, Radius = Radius, Height = Height, Range = Range, FireInterval = FireInterval,
        Damage = Damage, ProjectileSpeed = ProjectileSpeed, Spread = Mathf.DegToRad(SpreadDegrees), Impulse = Impulse,
        HoldRadius = HoldRadius, FormationSpacing = FormationSpacing,
    };

    protected override void ValidateFields(List<string> p)
    {
        if (Cost < 0) p.Add("Cost must be >= 0.");
        if (Members is < 1 or > 12) p.Add("Members must be 1..12.");
        Positive(p, nameof(MemberHp), MemberHp);
        NonNegative(p, nameof(KineticArmour), KineticArmour);
        NonNegative(p, nameof(EnergyArmour), EnergyArmour);
        Positive(p, nameof(Speed), Speed);
        Positive(p, nameof(Radius), Radius);
        Positive(p, nameof(Height), Height);
        Positive(p, nameof(Range), Range);
        Positive(p, nameof(FireInterval), FireInterval);
        NonNegative(p, nameof(Damage), Damage);
        Positive(p, nameof(ProjectileSpeed), ProjectileSpeed);
        Positive(p, nameof(HoldRadius), HoldRadius);
        Positive(p, nameof(FormationSpacing), FormationSpacing);
    }
}
