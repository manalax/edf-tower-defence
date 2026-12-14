namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Td;
using Godot;

/// <summary>Placement tunables (one instance: <c>data/rules/build_rules.tres</c>, F3.3, GDD §6.2).</summary>
[GlobalClass]
public partial class BuildRulesDef : DefBase
{
    public override string IdPrefix => "rules.";

    /// <summary>Steepest terrain allowed under any footprint cell, degrees.</summary>
    [Export] public float MaxSlopeDegrees { get; set; } = 15f;

    /// <summary>Largest terrain height difference allowed under a footprint, m.</summary>
    [Export] public float MaxHeightSpread { get; set; } = 1.5f;

    public BuildRules ToRules() => new() { MaxSlopeDegrees = MaxSlopeDegrees, MaxHeightSpread = MaxHeightSpread };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(MaxSlopeDegrees), MaxSlopeDegrees);
        Positive(p, nameof(MaxHeightSpread), MaxHeightSpread);
    }
}
