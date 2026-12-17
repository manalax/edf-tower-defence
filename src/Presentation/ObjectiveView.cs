namespace Bulwark.Presentation;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Mission;
using Godot;

/// <summary>
/// Placeholder objective visuals (F5.3): a Forward Hive mound (a squat dome with glowing vents that sags and darkens
/// as it loses HP, gone when destroyed) and a Data Cache beacon (a pillar whose glow rises with the upload).
/// Presentation only: reads <see cref="ObjectiveSim"/>. Rescue squads use the squad renderer.
/// </summary>
public partial class ObjectiveView : Node3D
{
    private ObjectiveSim? _sim;
    private readonly List<(int Index, Node3D Root, StandardMaterial3D Glow)> _views = new();
    private int _builtFor = -1;
    private object? _builtList;

    /// <summary>Number of objective visuals currently shown (tests).</summary>
    public int ShownCount { get; private set; }

    public override void _Ready() => Bootstrap.Services.TryGet(out _sim);

    public override void _Process(double delta)
    {
        var sim = _sim;
        if (sim is null) return;
        if (!ReferenceEquals(_builtList, sim.Objectives) || _builtFor != sim.Objectives.Count) Rebuild(sim);
        int shown = 0;
        foreach (var (index, root, glow) in _views)
        {
            if (index >= sim.Objectives.Count) { root.Visible = false; continue; }
            var o = sim.Objectives[index];
            root.GlobalPosition = o.Position;
            switch (o.Stats.Kind)
            {
                case ObjectiveKind.Hive:
                    root.Visible = o.Status == ObjectiveStatus.Active;
                    float hp = o.Stats.HiveHp > 0f ? o.Hp / o.Stats.HiveHp : 0f;
                    root.Scale = new Vector3(1f, 0.55f + 0.45f * hp, 1f);
                    glow.EmissionEnergyMultiplier = 0.4f + 2.2f * hp;
                    break;
                case ObjectiveKind.Cache:
                    root.Visible = true;
                    glow.EmissionEnergyMultiplier = o.Status == ObjectiveStatus.Complete ? 4f : 0.5f + 3f * o.Progress;
                    glow.Emission = o.Status == ObjectiveStatus.Complete ? new Color(0.4f, 1f, 0.9f) : new Color(1f, 0.8f, 0.3f);
                    break;
            }
            if (root.Visible) shown++;
        }
        ShownCount = shown;
    }

    private void Rebuild(ObjectiveSim sim)
    {
        foreach (var v in _views) v.Root.QueueFree();
        _views.Clear();
        _builtList = sim.Objectives;
        _builtFor = sim.Objectives.Count;
        for (int i = 0; i < sim.Objectives.Count; i++)
        {
            var o = sim.Objectives[i];
            if (o.Stats.Kind == ObjectiveKind.Hive) _views.Add((i, BuildHive(o.Stats.HiveRadius, out var g), g));
            else if (o.Stats.Kind == ObjectiveKind.Cache) _views.Add((i, BuildCache(out var g), g));
        }
    }

    private Node3D BuildHive(float radius, out StandardMaterial3D glow)
    {
        var root = new Node3D { Name = "Hive" };
        AddChild(root);
        var shell = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.22f, 0.2f), Roughness = 0.9f };
        var dome = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius, Height = radius * 1.4f, RadialSegments = 20, Rings = 10 },
            MaterialOverride = shell,
        };
        root.AddChild(dome);
        glow = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.5f, 0.2f), EmissionEnabled = true, Emission = new Color(1f, 0.45f, 0.15f) };
        for (int k = 0; k < 5; k++)
        {
            float a = k * Mathf.Tau / 5f;
            var vent = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = radius * 0.22f, Height = radius * 0.44f },
                MaterialOverride = glow,
                Position = new Vector3(Mathf.Cos(a) * radius * 0.7f, radius * 0.3f, Mathf.Sin(a) * radius * 0.7f),
            };
            root.AddChild(vent);
        }
        return root;
    }

    private Node3D BuildCache(out StandardMaterial3D glow)
    {
        var root = new Node3D { Name = "Cache" };
        AddChild(root);
        var baseMat = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.32f, 0.35f), Roughness = 0.6f };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.4f, 0.8f, 2.4f) }, MaterialOverride = baseMat, Position = new Vector3(0, 0.4f, 0) });
        glow = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.85f, 0.4f), EmissionEnabled = true, Emission = new Color(1f, 0.8f, 0.3f) };
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.5f, Height = 5f }, MaterialOverride = glow, Position = new Vector3(0, 3.3f, 0) });
        return root;
    }
}
