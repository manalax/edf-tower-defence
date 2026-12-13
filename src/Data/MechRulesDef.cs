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

    [ExportGroup("Knockdown (F2.8)")]
    [Export] public float KnockdownWindow { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float KnockdownMinHitFraction { get; set; } = 0.25f;
    [Export] public float KnockdownRestSeconds { get; set; } = 1.5f;
    [Export] public float KnockdownMaxSeconds { get; set; } = 4f;
    [Export] public float KnockdownEarlyGetUpAfter { get; set; } = 0.8f;
    [Export] public float KnockdownEarlyGetUpEnergy { get; set; } = 250f;
    [Export] public float GetUpSeconds { get; set; } = 0.6f;
    [Export] public float KnockdownImmunitySeconds { get; set; } = 1.5f;
    [Export] public float TumbleLaunchSpeed { get; set; } = 5f;
    [Export] public float TumbleLaunchUpSpeed { get; set; } = 3f;
    [Export] public float TumbleSpin { get; set; } = 2.5f;

    public MechRules ToRules() => new()
    {
        Gravity = Gravity,
        MaxAimLead = Mathf.DegToRad(MaxAimLeadDegrees),
        PitchLimit = Mathf.DegToRad(PitchLimitDegrees),
        WeightPenalty = WeightPenalty,
        RedlineRecoverFraction = RedlineRecoverFraction,
        Knockdown = new KnockdownRules
        {
            Window = KnockdownWindow, MinHitFraction = KnockdownMinHitFraction, RestSeconds = KnockdownRestSeconds,
            MaxSeconds = KnockdownMaxSeconds, EarlyGetUpAfter = KnockdownEarlyGetUpAfter, EarlyGetUpEnergy = KnockdownEarlyGetUpEnergy,
            GetUpSeconds = GetUpSeconds, ImmunitySeconds = KnockdownImmunitySeconds, LaunchSpeed = TumbleLaunchSpeed,
            LaunchUpSpeed = TumbleLaunchUpSpeed, Spin = TumbleSpin,
        },
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Gravity), Gravity);
        Positive(p, nameof(MaxAimLeadDegrees), MaxAimLeadDegrees);
        Positive(p, nameof(PitchLimitDegrees), PitchLimitDegrees);
        if (WeightPenalty is < 0f or >= 1f) p.Add("WeightPenalty must be in [0, 1).");
        if (RedlineRecoverFraction is <= 0f or > 1f) p.Add("RedlineRecoverFraction must be in (0, 1].");
        Positive(p, nameof(KnockdownWindow), KnockdownWindow);
        if (KnockdownMinHitFraction is < 0f or > 1f) p.Add("KnockdownMinHitFraction must be in [0, 1].");
        Positive(p, nameof(KnockdownRestSeconds), KnockdownRestSeconds);
        Positive(p, nameof(KnockdownMaxSeconds), KnockdownMaxSeconds);
        NonNegative(p, nameof(KnockdownEarlyGetUpAfter), KnockdownEarlyGetUpAfter);
        NonNegative(p, nameof(KnockdownEarlyGetUpEnergy), KnockdownEarlyGetUpEnergy);
        Positive(p, nameof(GetUpSeconds), GetUpSeconds);
        NonNegative(p, nameof(KnockdownImmunitySeconds), KnockdownImmunitySeconds);
        NonNegative(p, nameof(TumbleLaunchSpeed), TumbleLaunchSpeed);
        NonNegative(p, nameof(TumbleLaunchUpSpeed), TumbleLaunchUpSpeed);
        NonNegative(p, nameof(TumbleSpin), TumbleSpin);
    }
}
