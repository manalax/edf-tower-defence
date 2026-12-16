namespace Bulwark.Data;

using Bulwark.Sim.Mission;
using Godot;

/// <summary>One wave of a mission (F5.1). Embedded in <see cref="MissionDef.Waves"/>; F5.2 adds spawn groups.</summary>
[GlobalClass]
public partial class WaveDef : Resource
{
    [Export] public string Label { get; set; } = "";

    /// <summary>Safety cap: a wave still running after this many seconds ends with its survivors alive.</summary>
    [Export] public float MaxDuration { get; set; } = 240f;

    /// <summary>A boss wave (F5.2 telegraphs it).</summary>
    [Export] public bool Boss { get; set; }

    public WaveStats ToStats() => new() { Label = Label, MaxDuration = MaxDuration, Boss = Boss };
}
