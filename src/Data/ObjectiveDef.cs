namespace Bulwark.Data;

using Bulwark.Sim.Mission;
using Godot;

/// <summary>One bonus objective of a mission (F5.3, GDD §10.2). Embedded in <see cref="MissionDef.Objectives"/>.</summary>
[GlobalClass]
public partial class ObjectiveDef : Resource
{
    [Export] public ObjectiveKind Kind { get; set; } = ObjectiveKind.Hive;
    [Export] public string DisplayName { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = "";

    /// <summary>Map marker (group <c>objective_markers</c>, meta <c>objective_id</c>). Unused by No-Leak.</summary>
    [Export] public string MarkerId { get; set; } = "";

    [ExportGroup("Rewards")]
    [Export] public int RewardPoints { get; set; }

    /// <summary>Debrief credits, victory only.</summary>
    [Export] public int RewardCredits { get; set; }

    /// <summary>A <c>secret.</c> id listed on the victory debrief (granted from M7). Empty = none.</summary>
    [Export] public string SecretUnlockId { get; set; } = "";

    [ExportGroup("Forward Hive")]
    [Export] public float HiveHp { get; set; } = 6000f;
    [Export] public float HiveRadius { get; set; } = 5f;

    /// <summary>The spawn point removed when the hive dies.</summary>
    [Export] public string SpawnPointId { get; set; } = "";
    [Export] public string GuardEnemyId { get; set; } = "enemy.skitter";
    [Export] public int GuardsStart { get; set; } = 10;
    [Export] public float GuardInterval { get; set; } = 20f;
    [Export] public int GuardBatch { get; set; } = 10;
    [Export] public int GuardCap { get; set; } = 50;
    [Export] public float GuardLeash { get; set; } = 25f;

    [ExportGroup("Rescue Stranded Squad")]
    [Export] public string SquadId { get; set; } = "squad.rifle_team";
    [Export] public float RescueRadius { get; set; } = 15f;

    [ExportGroup("Data Cache")]
    [Export] public float CacheRadius { get; set; } = 12f;
    [Export] public float CacheSeconds { get; set; } = 45f;
    [Export] public int AmbushSkitters { get; set; } = 30;
    [Export] public int AmbushSpitters { get; set; } = 6;
    [Export] public float AmbushMin { get; set; } = 35f;
    [Export] public float AmbushMax { get; set; } = 45f;

    public ObjectiveStats ToStats() => new()
    {
        Kind = Kind, DisplayName = DisplayName ?? "", Description = Description ?? "", MarkerId = MarkerId ?? "",
        RewardPoints = RewardPoints, RewardCredits = RewardCredits, SecretUnlockId = SecretUnlockId ?? "",
        HiveHp = HiveHp, HiveRadius = HiveRadius, SpawnPointId = SpawnPointId ?? "", GuardEnemyId = GuardEnemyId ?? "",
        GuardsStart = GuardsStart, GuardInterval = GuardInterval, GuardBatch = GuardBatch, GuardCap = GuardCap, GuardLeash = GuardLeash,
        SquadId = SquadId ?? "", RescueRadius = RescueRadius,
        CacheRadius = CacheRadius, CacheSeconds = CacheSeconds, AmbushSkitters = AmbushSkitters, AmbushSpitters = AmbushSpitters,
        AmbushMin = AmbushMin, AmbushMax = AmbushMax,
    };
}
