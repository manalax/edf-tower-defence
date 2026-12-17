namespace Bulwark.Data;

using Bulwark.Sim.Mission;
using Godot;

/// <summary>One spawn group of a wave (F5.2, GDD §9.3). Embedded in <see cref="WaveDef.Groups"/>.</summary>
[GlobalClass]
public partial class SpawnGroupDef : Resource
{
    /// <summary>An <c>enemy.</c> id.</summary>
    [Export] public string EnemyId { get; set; } = "enemy.skitter";

    [Export] public int Count { get; set; } = 10;

    /// <summary>Spawn point name on the map; "" = the first point, "*" = round-robin over all points.</summary>
    [Export] public string SpawnPoint { get; set; } = "";

    /// <summary>Seconds after the wave starts.</summary>
    [Export] public float StartTime { get; set; }

    /// <summary>Seconds to spread the group over (0 = all at once).</summary>
    [Export] public float Duration { get; set; } = 30f;

    public SpawnGroupStats ToStats() => new()
    {
        EnemyId = EnemyId ?? "", Count = Count, SpawnPoint = SpawnPoint ?? "", StartTime = StartTime, Duration = Duration,
    };
}
