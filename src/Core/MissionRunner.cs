namespace Bulwark.Core;

using Godot;

/// <summary>
/// Puts a mission on a level (F5.1): on ready it loads <see cref="MissionId"/> into the MissionSim (Briefing, world
/// paused). Scenes without one (the test sandbox) stay a free sandbox with no mission phases.
/// </summary>
public partial class MissionRunner : Node
{
    [Export] public string MissionId { get; set; } = "mission.greybox_test";

    public override void _Ready()
    {
        var b = GetNodeOrNull<Bootstrap>("/root/Bootstrap");
        if (b is null || !b.LoadMission(MissionId)) GD.PushError($"MissionRunner: mission '{MissionId}' not found.");
    }

    public override void _ExitTree()
    {
        // Leaving the level drops the mission (a reload loads it again).
        if (Bootstrap.Services.TryGet(out Bulwark.Sim.Mission.MissionSim? sim)) sim.Unload();
        if (Bootstrap.Services.TryGet(out GameClock? clock)) clock.Paused = false;
    }
}
