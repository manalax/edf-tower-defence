namespace Bulwark.Presentation;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Td;
using Godot;

/// <summary>
/// Emplacement visuals (F3.4; placeholder art): Autocannons use the shared turret model aimed from the sim brain,
/// Barricades are wall blocks. A supply drone carries each one down during deploy, then it unpacks; tier pips and
/// an HP bar show above it. Presentation only: reads <see cref="EmplacementSim"/>.
/// </summary>
public partial class EmplacementView : Node3D
{
    private const float DropHeight = 40f;
    private const float LandFraction = 2.5f / 3f;

    private sealed class Visual
    {
        public Node3D Root = null!;
        public Node3D Model = null!;
        public Node3D Drone = null!;
        public Node3D? Head;
        public Node3D? Barrels;
        public MeshInstance3D[] Pips = Array.Empty<MeshInstance3D>();
        public MeshInstance3D HpBar = null!;
        public MeshInstance3D HpBack = null!;
        public float Yaw, Pitch;
    }

    private readonly Dictionary<int, Visual> _views = new();
    private EmplacementSim? _sim;
    private EventBus? _events;
    private StandardMaterial3D? _wall, _drone, _pip, _hp, _hpBack;

    public int NodeCount => _views.Count;

    /// <summary>True while emplacement <paramref name="id"/> is shown with its drone (deploying).</summary>
    public bool IsDroneVisible(int id) => _views.TryGetValue(id, out var v) && v.Drone.Visible;

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _sim);
        _wall = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.40f), Roughness = 0.85f };
        _drone = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.3f, 0.32f) };
        _pip = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.68f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _hp = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.95f, 1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled };
        _hpBack = new StandardMaterial3D { AlbedoColor = new Color(0f, 0f, 0f, 0.5f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled };
        if (Bootstrap.Services.TryGet(out _events)) _events.Subscribe<StructureRemoved>(OnRemoved);
    }

    public override void _ExitTree() => _events?.Unsubscribe<StructureRemoved>(OnRemoved);

    private void OnRemoved(in StructureRemoved e)
    {
        if (_views.Remove(e.Id, out var v)) v.Root.QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_sim is null) return;
        foreach (var e in _sim.All)
            if (!_views.ContainsKey(e.Id)) _views[e.Id] = Create(e);
        foreach (var e in _sim.All) UpdateVisual(e, _views[e.Id], (float)delta);
    }

    private Visual Create(Emplacement e)
    {
        float cell = _sim!.CellSize;
        var v = new Visual { Root = new Node3D { Name = $"Emplacement{e.Id}" } };
        AddChild(v.Root);
        v.Root.GlobalPosition = e.Centre;
        v.Model = new Node3D { Name = "Model" };
        v.Root.AddChild(v.Model);
        if (e.Stats.Kind == EmplacementKind.Turret)
        {
            var (head, barrels, _) = TurretModel.Build(v.Model, 0.9f);
            v.Head = head;
            v.Barrels = barrels;
        }
        else
        {
            var size = new Vector3(e.SizeI * cell - 0.15f, e.Stats.Height, e.SizeJ * cell - 0.15f);
            v.Model.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = _wall, Position = new Vector3(0, size.Y * 0.5f - 0.1f, 0) });
        }
        v.Drone = new Node3D { Name = "Drone" };
        v.Drone.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(3.2f, 0.7f, 3.2f) }, MaterialOverride = _drone, Position = new Vector3(0, e.Stats.Height + 1.2f, 0) });
        v.Model.AddChild(v.Drone);
        float top = e.Stats.Height + 0.8f;
        v.Pips = new MeshInstance3D[3];
        for (int i = 0; i < 3; i++)
        {
            v.Pips[i] = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.25f, 0.25f, 0.25f) }, MaterialOverride = _pip, Position = new Vector3((i - 1) * 0.4f, top, 0) };
            v.Root.AddChild(v.Pips[i]);
        }
        v.HpBack = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2.2f, 0.22f) }, MaterialOverride = _hpBack, Position = new Vector3(0, top + 0.45f, 0) };
        v.HpBar = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2.1f, 0.14f) }, MaterialOverride = _hp, Position = new Vector3(0, top + 0.45f, 0.01f) };
        v.Root.AddChild(v.HpBack);
        v.Root.AddChild(v.HpBar);
        return v;
    }

    private void UpdateVisual(Emplacement e, Visual v, float dt)
    {
        float progress = e.Stats.DeploySeconds > 0f ? 1f - Math.Clamp(e.DeployLeft / e.Stats.DeploySeconds, 0f, 1f) : 1f;
        if (progress < LandFraction)
        {
            float f = 1f - progress / LandFraction;
            v.Model.Position = new Vector3(0, DropHeight * f * f, 0);
            v.Model.Scale = Vector3.One;
            v.Drone.Visible = true;
        }
        else
        {
            v.Model.Position = Vector3.Zero;
            v.Drone.Visible = !e.Deployed;
            float u = Math.Clamp((progress - LandFraction) / (1f - LandFraction), 0f, 1f);
            float bounce = e.Deployed ? 1f : 0.85f + 0.15f * MathF.Sin(u * MathF.PI * 0.5f);
            v.Model.Scale = new Vector3(1f, bounce, 1f);
        }
        for (int i = 0; i < 3; i++) v.Pips[i].Visible = i <= e.Tier;
        float hp = e.MaxHp > 0f ? Math.Clamp(e.Hp / e.MaxHp, 0f, 1f) : 0f;
        bool showHp = hp < 0.999f;
        v.HpBar.Visible = v.HpBack.Visible = showHp;
        v.HpBar.Scale = new Vector3(Math.Max(hp, 0.001f), 1f, 1f);
        if (v.Head is not null && v.Barrels is not null && e.Brain is { } b)
        {
            float k = 1f - MathF.Exp(-dt * 20f);
            v.Yaw += Mathf.Wrap(b.Yaw - v.Yaw, -MathF.PI, MathF.PI) * k;
            v.Pitch += (b.Pitch - v.Pitch) * k;
            v.Head.Rotation = new Vector3(0, v.Yaw, 0);
            v.Barrels.Rotation = new Vector3(v.Pitch, 0, 0);
        }
    }
}
