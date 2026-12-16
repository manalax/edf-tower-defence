namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Pings;
using Godot;

/// <summary>Ping tunables (one instance: <c>data/rules/ping_rules.tres</c>, F4.7, GDD §5.1).</summary>
[GlobalClass]
public partial class PingRulesDef : DefBase
{
    public override string IdPrefix => "rules.";

    /// <summary>Seconds a ping stays up.</summary>
    [Export] public float Lifetime { get; set; } = 8f;

    /// <summary>Active pings per player; a new one past the cap replaces the owner's oldest.</summary>
    [Export] public int PerPlayerCap { get; set; } = 3;

    /// <summary>Minimum seconds between one player's pings (host rate limit).</summary>
    [Export] public float MinInterval { get; set; } = 0.5f;

    /// <summary>Seconds an enemy ping lingers after its enemy dies.</summary>
    [Export] public float KilledFade { get; set; } = 1.5f;

    public PingRules ToRules() => new() { Lifetime = Lifetime, PerPlayerCap = PerPlayerCap, MinInterval = MinInterval, KilledFade = KilledFade };

    protected override void ValidateFields(List<string> p)
    {
        Positive(p, nameof(Lifetime), Lifetime);
        if (PerPlayerCap < 1) p.Add("PerPlayerCap must be >= 1.");
        NonNegative(p, nameof(MinInterval), MinInterval);
        NonNegative(p, nameof(KilledFade), KilledFade);
    }
}
