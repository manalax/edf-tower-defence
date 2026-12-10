namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Mech;
using Godot;

/// <summary>Global mech tunables (one instance: <c>data/rules/mech_rules.tres</c>).</summary>
[GlobalClass]
public partial class MechRulesDef : DefBase
{
    public override string IdPrefix => "rules.";

    [Export] public float Gravity { get; set; } = 20f;
    [Export] public float MaxAimLeadDegrees { get; set; } = 45f;
    [Export] public float PitchLimitDegrees { get; set; } = 60f;
    /// <summary>The 0.5 in 1 − 0.5 × (load / capacity), GDD §3.2.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float WeightPenalty { get; set; } = 0.5f;
    /// <summary>Redline clears at this energy fraction, GDD §3.1.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float RedlineRecoverFraction { get; set; } = 0.3f;

    public MechRules ToRules() => new()
    {
        Gravity = Gravity,
        MaxAimLead = Mathf.DegToRad(MaxAimLeadDegrees),
        PitchLimit = Mathf.DegToRad(PitchLimitDegrees),
        WeightPenalty = WeightPenalty,
        RedlineRecoverFraction = RedlineRecoverFraction,
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Gravity), Gravity);
        Positive(p, nameof(MaxAimLeadDegrees), MaxAimLeadDegrees);
        Positive(p, nameof(PitchLimitDegrees), PitchLimitDegrees);
        if (WeightPenalty is < 0f or >= 1f) p.Add("WeightPenalty must be in [0, 1).");
        if (RedlineRecoverFraction is <= 0f or > 1f) p.Add("RedlineRecoverFraction must be in (0, 1].");
    }
}
