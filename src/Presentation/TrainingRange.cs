namespace Bulwark.Presentation;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Sandbox training range (F1.6): adds training dummies to the sim on ready (removes them on exit) and
/// draws them as plain grey capsules. Lock feedback is the HUD's job (F1.8). A handful of props, so one
/// node per dummy is fine (the swarm uses MultiMesh).
/// </summary>
public partial class TrainingRange : Node3D
{
    /// <summary>Dummy positions (x, z); height is placed above the terrain automatically.</summary>
    [Export] public Vector2[] Positions { get; set; } = { new(-12f, 25f), new(0f, 15f) };

    /// <summary>Ping-pong speed per dummy, m/s (0 = static).</summary>
    [Export] public float[] Speeds { get; set; } = { 0f, 8f };

    /// <summary>Ping-pong half-span along X per dummy, m.</summary>
    [Export] public float[] HalfSpans { get; set; } = { 0f, 12f };

    [Export] public float HeightAboveGround { get; set; } = 2.0f;

    private DummyTargets? _dummies;
    private GameClock? _clock;
    private readonly List<MeshInstance3D> _views = new();
    private int _first;

    public override void _Ready()
    {
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        if (!Bootstrap.Services.TryGet(out _dummies)) return;
        Bootstrap.Services.TryGet(out _clock);
        Bootstrap.Services.TryGet<SimWorld>(out var world);
        var hf = world?.HeightField;
        var material = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.55f, 0.55f) };

        _first = _dummies.Count;
        for (int i = 0; i < Positions.Length; i++)
        {
            var p = Positions[i];
            float speed = i < Speeds.Length ? Speeds[i] : 0f;
            float half = i < HalfSpans.Length ? HalfSpans[i] : 0f;
            // Highest ground along the path, so a moving dummy never dips into a slope.
            float ground = float.MinValue;
            for (float dx = -half; dx <= half + 0.01f; dx += 1f)
                ground = Mathf.Max(ground, hf?.Sample(p.X + dx, p.Y) ?? 0f);
            _dummies.Add(new Vector3(p.X, ground + HeightAboveGround, p.Y), Vector3.Right, speed, half);
            var mesh = new MeshInstance3D
            {
                Name = $"Dummy{i}",
                Mesh = new CapsuleMesh { Radius = 1.0f, Height = 3.4f, Material = material },
                PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            };
            AddChild(mesh);
            _views.Add(mesh);
        }
    }

    public override void _ExitTree() => _dummies?.Clear();

    public override void _Process(double delta)
    {
        if (_dummies is null) return;
        float alpha = _clock?.Alpha ?? 1f;
        for (int k = 0; k < _views.Count; k++)
        {
            int i = _first + k;
            if (i >= _dummies.Count) break;
            _views[k].GlobalPosition = _dummies.PrevPosition[i].Lerp(_dummies.Position[i], alpha);
        }
    }

    /// <summary>The dummy's target ID (for tests).</summary>
    public int TargetIdOf(int index) => DummyTargets.IdOf(_first + index);
}
