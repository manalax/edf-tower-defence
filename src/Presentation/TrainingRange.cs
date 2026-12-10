namespace Bulwark.Presentation;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Net;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Sandbox training range (F1.6): adds training dummies to the sim on ready (removes them on exit) and
/// draws them. Presentation: each dummy is a capsule tinted by the local mech's FCS state (grey idle,
/// cyan = soft-lock primary, orange = missile-locked) with a lock-count label. A handful of props, so
/// one node per dummy is fine (the swarm uses MultiMesh).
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

    private static readonly Color Idle = new(0.55f, 0.55f, 0.55f);
    private static readonly Color SoftLocked = new(0.35f, 0.95f, 1f);
    private static readonly Color MissileLocked = new(1f, 0.6f, 0.15f);

    private DummyTargets? _dummies;
    private GameClock? _clock;
    private MechRegistry? _mechs;
    private readonly List<(MeshInstance3D Mesh, StandardMaterial3D Material, Label3D Label)> _views = new();
    private int _first;

    public override void _Ready()
    {
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        if (!Bootstrap.Services.TryGet(out _dummies)) return;
        Bootstrap.Services.TryGet(out _clock);
        Bootstrap.Services.TryGet(out _mechs);
        Bootstrap.Services.TryGet<SimWorld>(out var world);
        var hf = world?.HeightField;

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
            _views.Add(MakeView(i));
        }
    }

    public override void _ExitTree() => _dummies?.Clear();

    private (MeshInstance3D, StandardMaterial3D, Label3D) MakeView(int i)
    {
        var material = new StandardMaterial3D { AlbedoColor = Idle, EmissionEnabled = true, Emission = Colors.Black };
        var mesh = new MeshInstance3D
        {
            Name = $"Dummy{i}",
            Mesh = new CapsuleMesh { Radius = 1.0f, Height = 3.4f, Material = material },
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
        };
        var label = new Label3D
        {
            Name = "Locks",
            Position = new Vector3(0f, 2.6f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 64,
            Modulate = MissileLocked,
            OutlineSize = 12,
            Text = "",
            NoDepthTest = true,
        };
        mesh.AddChild(label);
        AddChild(mesh);
        return (mesh, material, label);
    }

    public override void _Process(double delta)
    {
        if (_dummies is null) return;
        float alpha = _clock?.Alpha ?? 1f;
        MechController? local = null;
        if (_mechs is not null && _mechs.TryGetMech(PeerIds.Host, out var sink)) local = sink as MechController;

        for (int k = 0; k < _views.Count; k++)
        {
            int i = _first + k;
            if (i >= _dummies.Count) break;
            var (mesh, material, label) = _views[k];
            mesh.GlobalPosition = _dummies.PrevPosition[i].Lerp(_dummies.Position[i], alpha);

            int id = DummyTargets.IdOf(i);
            int locks = local?.GetLocksOn(id) ?? 0;
            bool primary = local is not null && local.GetPrimaryTargetId() == id;
            var color = locks > 0 ? MissileLocked : primary ? SoftLocked : Idle;
            material.AlbedoColor = color;
            material.Emission = color == Idle ? Colors.Black : color * 0.6f;
            label.Text = locks > 0 ? new string('◆', locks) : "";
        }
    }

    /// <summary>Lock state of a dummy for tests: 0 idle, 1 soft-locked, 2 missile-locked.</summary>
    public int ViewStateOf(int index)
    {
        var c = _views[index].Material.AlbedoColor;
        return c == MissileLocked ? 2 : c == SoftLocked ? 1 : 0;
    }

    /// <summary>The dummy's target ID (for tests).</summary>
    public int TargetIdOf(int index) => DummyTargets.IdOf(_first + index);
}
