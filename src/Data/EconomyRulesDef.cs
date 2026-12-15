namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Td;
using Godot;

/// <summary>Team-point economy tunables (one instance: <c>data/rules/economy_rules.tres</c>, F3.2, GDD §6.3).</summary>
[GlobalClass]
public partial class EconomyRulesDef : DefBase
{
    public override string IdPrefix => "rules.";

    /// <summary>Points the team starts a mission with until <c>MissionDef</c> (F5.1) sets its own.</summary>
    [Export] public int StartingPoints { get; set; } = 500;

    /// <summary>Scales every enemy's <c>KillPoints</c> (difficulty / tuning knob).</summary>
    [Export] public float KillPointsMultiplier { get; set; } = 1f;

    /// <summary>Fraction of the spent points returned when an emplacement is sold (F3.4).</summary>
    [Export(PropertyHint.Range, "0,1,0.05")] public float SellRefundFraction { get; set; } = 0.5f;

    /// <summary>Sell refund during the prep phase (F5.1).</summary>
    [Export(PropertyHint.Range, "0,1,0.05")] public float PrepSellRefundFraction { get; set; } = 0.75f;

    /// <summary>NPC squads alive at once (GDD §7.2).</summary>
    [Export] public int MaxSquads { get; set; } = 6;

    public EconomyRules ToRules() => new()
    {
        StartingPoints = StartingPoints,
        KillPointsMultiplier = KillPointsMultiplier,
        SellRefundFraction = SellRefundFraction,
        PrepSellRefundFraction = PrepSellRefundFraction,
        MaxSquads = MaxSquads,
    };

    protected override void ValidateFields(List<string> p)
    {
        if (StartingPoints < 0) p.Add("StartingPoints must be >= 0.");
        NonNegative(p, nameof(KillPointsMultiplier), KillPointsMultiplier);
        if (SellRefundFraction is < 0f or > 1f) p.Add("SellRefundFraction must be in 0..1.");
        if (PrepSellRefundFraction is < 0f or > 1f) p.Add("PrepSellRefundFraction must be in 0..1.");
        if (MaxSquads < 0) p.Add("MaxSquads must be >= 0.");
    }
}
