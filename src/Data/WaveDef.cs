namespace Bulwark.Data;

using Bulwark.Sim.Mission;
using Godot;

/// <summary>One wave of a mission (F5.1). Embedded in <see cref="MissionDef.Waves"/>; its spawn groups (F5.2)
/// play out on a timeline from the wave's start.</summary>
[GlobalClass]
public partial class WaveDef : Resource
{
    [Export] public string Label { get; set; } = "";

    /// <summary>Safety cap: a wave still running after this many seconds ends with its survivors alive.</summary>
    [Export] public float MaxDuration { get; set; } = 240f;

    /// <summary>A boss wave (telegraphs come with the first boss/elite).</summary>
    [Export] public bool Boss { get; set; }

    [Export] public Godot.Collections.Array<SpawnGroupDef> Groups { get; set; } = new();

    public WaveStats ToStats()
    {
        var groups = new SpawnGroupStats[Groups.Count];
        for (int i = 0; i < groups.Length; i++) groups[i] = Groups[i].ToStats();
        return new WaveStats { Label = Label, MaxDuration = MaxDuration, Boss = Boss, Groups = groups };
    }
}
