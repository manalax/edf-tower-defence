namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Mission;
using Godot;

/// <summary>A defence mission (F5.1, GDD §10.1): phase timings, waves, starting points and payout.</summary>
[GlobalClass]
public partial class MissionDef : DefBase
{
    public override string IdPrefix => "mission.";

    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = "";

    [Export] public Godot.Collections.Array<WaveDef> Waves { get; set; } = new();

    [Export] public float PrepSeconds { get; set; } = 60f;
    [Export] public float IntermissionSeconds { get; set; } = 20f;

    /// <summary>The briefing deploys by itself after this many (real) seconds.</summary>
    [Export] public float BriefingAutoDeploySeconds { get; set; } = 15f;

    /// <summary>Team points at deploy; −1 = the economy default.</summary>
    [Export] public int StartingPoints { get; set; } = -1;

    /// <summary>Enemy types shown in the briefing (F5.2 can derive them from the waves).</summary>
    [Export] public string[] EnemyIds { get; set; } = System.Array.Empty<string>();

    [ExportGroup("Payout (credits)")]
    [Export] public int BasePayout { get; set; } = 1000;
    [Export] public int PerWavePayout { get; set; } = 300;
    [Export] public float CreditsPerKillPoint { get; set; } = 1f;

    /// <summary>FOB bonus at full HP, as a fraction of <see cref="BasePayout"/> (scaled by HP left).</summary>
    [Export] public float FobBonusFraction { get; set; } = 0.5f;

    /// <summary>Defeat pays this fraction of the per-wave and kill parts (no base, no FOB bonus).</summary>
    [Export] public float DefeatFraction { get; set; } = 0.5f;

    /// <summary>F5.6: false locks the gameplay-changing debug commands (spawn, clear, skip, repair, points…) while
    /// this mission is loaded. Read-only debug views (overlay, flow draw) are unaffected.</summary>
    [Export] public bool AllowDebugCommands { get; set; } = true;

    /// <summary>Bonus objectives (F5.3, GDD §10.2; 1–3 for real missions).</summary>
    [Export] public Godot.Collections.Array<ObjectiveDef> Objectives { get; set; } = new();

    public MissionStats ToStats()
    {
        var objectives = new ObjectiveStats[Objectives.Count];
        for (int i = 0; i < objectives.Length; i++) objectives[i] = Objectives[i].ToStats();
        var waves = new WaveStats[Waves.Count];
        for (int i = 0; i < waves.Length; i++) waves[i] = Waves[i].ToStats();
        return new MissionStats
        {
            Id = Id, DisplayName = DisplayName, Description = Description, Waves = waves, PrepSeconds = PrepSeconds,
            IntermissionSeconds = IntermissionSeconds, BriefingAutoDeploySeconds = BriefingAutoDeploySeconds,
            StartingPoints = StartingPoints, EnemyIds = EnemyIds is { Length: > 0 } ? EnemyIds : DeriveEnemyIds(waves), BasePayout = BasePayout,
            PerWavePayout = PerWavePayout, CreditsPerKillPoint = CreditsPerKillPoint, FobBonusFraction = FobBonusFraction,
            DefeatFraction = DefeatFraction, Objectives = objectives, AllowDebugCommands = AllowDebugCommands,
        };
    }

    /// <summary>The enemy ids the waves spawn, in first-seen order (for the briefing when EnemyIds is empty).</summary>
    private static string[] DeriveEnemyIds(WaveStats[] waves)
    {
        var ids = new List<string>();
        foreach (var w in waves)
            foreach (var g in w.Groups)
                if (!ids.Contains(g.EnemyId)) ids.Add(g.EnemyId);
        return ids.ToArray();
    }

    protected override void ValidateFields(List<string> p)
    {
        if (Waves.Count < 1) p.Add("Waves must have at least 1 entry.");
        for (int i = 0; i < Waves.Count; i++)
        {
            if (Waves[i] is null || Waves[i].MaxDuration <= 0f) { p.Add($"Waves[{i}] needs a MaxDuration > 0."); continue; }
            for (int j = 0; j < Waves[i].Groups.Count; j++)
            {
                var g = Waves[i].Groups[j];
                string at = $"Waves[{i}].Groups[{j}]";
                if (g is null) { p.Add($"{at} is empty."); continue; }
                if (string.IsNullOrEmpty(g.EnemyId) || !g.EnemyId.StartsWith("enemy.", System.StringComparison.Ordinal))
                    p.Add($"{at}.EnemyId must be an 'enemy.' id.");
                if (g.Count < 1) p.Add($"{at}.Count must be >= 1.");
                if (g.StartTime < 0f || g.Duration < 0f) p.Add($"{at} StartTime/Duration must be >= 0.");
            }
        }
        NonNegative(p, nameof(PrepSeconds), PrepSeconds);
        NonNegative(p, nameof(IntermissionSeconds), IntermissionSeconds);
        NonNegative(p, nameof(BriefingAutoDeploySeconds), BriefingAutoDeploySeconds);
        if (StartingPoints < -1) p.Add("StartingPoints must be >= -1.");
        if (BasePayout < 0 || PerWavePayout < 0) p.Add("Payouts must be >= 0.");
        NonNegative(p, nameof(CreditsPerKillPoint), CreditsPerKillPoint);
        NonNegative(p, nameof(FobBonusFraction), FobBonusFraction);
        if (DefeatFraction is < 0f or > 1f) p.Add("DefeatFraction must be in 0..1.");
        for (int i = 0; i < Objectives.Count; i++)
        {
            var o = Objectives[i];
            string at = $"Objectives[{i}]";
            if (o is null) { p.Add($"{at} is empty."); continue; }
            if (string.IsNullOrEmpty(o.DisplayName)) p.Add($"{at} needs a DisplayName.");
            if (o.Kind != ObjectiveKind.NoLeak && string.IsNullOrEmpty(o.MarkerId)) p.Add($"{at} needs a MarkerId.");
            if (o.RewardPoints < 0 || o.RewardCredits < 0) p.Add($"{at} rewards must be >= 0.");
            if (!string.IsNullOrEmpty(o.SecretUnlockId) && !o.SecretUnlockId.StartsWith("secret.", System.StringComparison.Ordinal))
                p.Add($"{at}.SecretUnlockId must be a 'secret.' id.");
            switch (o.Kind)
            {
                case ObjectiveKind.Hive:
                    if (o.HiveHp <= 0f || o.HiveRadius <= 0f) p.Add($"{at} hive needs HP and radius > 0.");
                    if (o.GuardInterval <= 0f || o.GuardCap < 0 || o.GuardBatch < 0 || o.GuardsStart < 0) p.Add($"{at} guard numbers are invalid.");
                    break;
                case ObjectiveKind.Rescue:
                    if (o.RescueRadius <= 0f) p.Add($"{at}.RescueRadius must be > 0.");
                    break;
                case ObjectiveKind.Cache:
                    if (o.CacheRadius <= 0f || o.CacheSeconds <= 0f) p.Add($"{at} cache needs radius and seconds > 0.");
                    if (o.AmbushMax < o.AmbushMin) p.Add($"{at}.AmbushMax must be >= AmbushMin.");
                    break;
            }
        }
    }
}
