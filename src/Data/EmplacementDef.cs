namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Td;
using Godot;

/// <summary>An emplacement (F3.4, GDD §6.4): footprint in 2 m cells, price, deploy time and three tiers.</summary>
[GlobalClass]
public partial class EmplacementDef : DefBase
{
    public override string IdPrefix => "emplacement.";

    [Export] public EmplacementKind Kind { get; set; }
    [Export] public int FootprintX { get; set; } = 2;
    [Export] public int FootprintZ { get; set; } = 2;
    [Export] public int Cost { get; set; } = 100;

    /// <summary>Visual height, m (also the aggro/collision volume height).</summary>
    [Export] public float Height { get; set; } = 2.5f;

    /// <summary>Supply-drone drop before it's active, s (GDD §6.2).</summary>
    [Export] public float DeploySeconds { get; set; } = 3f;

    /// <summary>Extra route length, m, for enemies crossing one footprint cell (GDD §6.5; F3.5). Barricades ≈ 40.</summary>
    [Export] public float BreachCost { get; set; } = 40f;

    /// <summary>Exactly three tiers, I → III.</summary>
    [Export] public Godot.Collections.Array<EmplacementTierDef> Tiers { get; set; } = new();

    public EmplacementStats ToStats()
    {
        var tiers = new EmplacementTier[Tiers.Count];
        for (int i = 0; i < tiers.Length; i++) tiers[i] = Tiers[i].ToTier();
        return new EmplacementStats
        {
            Id = Id, DisplayName = DisplayName, Kind = Kind, FootprintX = FootprintX, FootprintZ = FootprintZ, Cost = Cost,
            Height = Height, DeploySeconds = DeploySeconds, BreachCost = BreachCost, Tiers = tiers,
        };
    }

    protected override void ValidateFields(List<string> p)
    {
        if (FootprintX is < 1 or > 16) p.Add("FootprintX must be 1..16.");
        if (FootprintZ is < 1 or > 16) p.Add("FootprintZ must be 1..16.");
        if (Cost < 0) p.Add("Cost must be >= 0.");
        Positive(p, nameof(Height), Height);
        NonNegative(p, nameof(DeploySeconds), DeploySeconds);
        NonNegative(p, nameof(BreachCost), BreachCost);
        if (Tiers.Count != 3) { p.Add("Tiers must have exactly 3 entries."); return; }
        for (int i = 0; i < 3; i++)
        {
            var t = Tiers[i];
            if (t is null) { p.Add($"Tier {i + 1} is missing."); continue; }
            if (t.Hp <= 0f) p.Add($"Tier {i + 1} Hp must be > 0.");
            if (i > 0 && t.UpgradeCost < 0) p.Add($"Tier {i + 1} UpgradeCost must be >= 0.");
            if (Kind == EmplacementKind.Turret && (t.Range <= 0f || t.FireInterval <= 0f || t.ProjectileSpeed <= 0f))
                p.Add($"Tier {i + 1}: turrets need Range, FireInterval and ProjectileSpeed > 0.");
        }
    }
}
