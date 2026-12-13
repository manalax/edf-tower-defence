namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Combat;
using Godot;

/// <summary>Global combat tunables (one instance: <c>data/rules/combat_rules.tres</c>, ARCHITECTURE §7).</summary>
[GlobalClass]
public partial class CombatRulesDef : DefBase
{
    public override string IdPrefix => "rules.";

    /// <summary>Armour curve: damage × K / (K + armour).</summary>
    [Export] public float ArmourK { get; set; } = 1000f;

    [ExportGroup("Friendly fire")]
    [Export(PropertyHint.Range, "0,1,0.05")] public float PlayerToPlayer { get; set; } = 0.25f;
    [Export(PropertyHint.Range, "0,1,0.05")] public float PlayerToNpcAlly { get; set; } = 0.25f;
    [Export(PropertyHint.Range, "0,1,0.05")] public float NpcToPlayer { get; set; }
    [Export(PropertyHint.Range, "0,1,0.05")] public float NpcToNpcAlly { get; set; }

    [ExportGroup("Splash")]
    [Export(PropertyHint.Range, "0,1,0.05")] public float SplashMinFraction { get; set; } = 0.25f;

    [ExportGroup("Knockdown")]
    /// <summary>Hit impulse × this = mech stability units (F2.8).</summary>
    [Export] public float MechImpulseScale { get; set; } = 12f;

    public CombatRules ToRules() => new()
    {
        ArmourK = ArmourK,
        PlayerToPlayer = PlayerToPlayer,
        PlayerToNpcAlly = PlayerToNpcAlly,
        NpcToPlayer = NpcToPlayer,
        NpcToNpcAlly = NpcToNpcAlly,
        SplashMinFraction = SplashMinFraction,
        MechImpulseScale = MechImpulseScale,
    };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(ArmourK), ArmourK);
        foreach (var (name, v) in new[] { (nameof(PlayerToPlayer), PlayerToPlayer), (nameof(PlayerToNpcAlly), PlayerToNpcAlly),
                     (nameof(NpcToPlayer), NpcToPlayer), (nameof(NpcToNpcAlly), NpcToNpcAlly), (nameof(SplashMinFraction), SplashMinFraction) })
            if (v is < 0f or > 1f) p.Add($"{name} must be in 0..1.");
        NonNegative(p, nameof(MechImpulseScale), MechImpulseScale);
    }
}
