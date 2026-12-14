namespace Bulwark.Presentation;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Td;
using Godot;

/// <summary>Placeholder grey blocks for placed structures (F3.3; F3.4 gives emplacements real visuals). Presentation only.</summary>
public partial class StructureView : Node3D
{
    private readonly Dictionary<int, MeshInstance3D> _blocks = new();
    private EventBus? _events;
    private BuildService? _build;
    private StandardMaterial3D? _mat;

    public int BlockCount => _blocks.Count;

    public override void _Ready()
    {
        _mat = new StandardMaterial3D { AlbedoColor = new Color(0.46f, 0.48f, 0.47f), Roughness = 0.8f };
        Bootstrap.Services.TryGet(out _build);
        if (!Bootstrap.Services.TryGet(out _events)) return;
        _events.Subscribe<StructurePlaced>(OnPlaced);
        _events.Subscribe<StructureRemoved>(OnRemoved);
        // Structures that already exist (scene reloaded mid-mission).
        if (_build?.Grid is { } grid)
            foreach (var s in grid.Structures)
                OnPlaced(new StructurePlaced(s.Id, s.TypeIndex, s.AnchorI, s.AnchorJ, s.SizeI, s.SizeJ, s.Rotation, s.Centre, s.Owner));
    }

    public override void _ExitTree()
    {
        _events?.Unsubscribe<StructurePlaced>(OnPlaced);
        _events?.Unsubscribe<StructureRemoved>(OnRemoved);
    }

    private void OnPlaced(in StructurePlaced e)
    {
        float cell = _build?.Grid?.Grid.CellSize ?? 2f;
        float h = _build is { } b && e.TypeIndex < b.Buildables.Count ? b.Buildables[e.TypeIndex].Height : 2f;
        var block = new MeshInstance3D
        {
            Name = $"Structure{e.Id}",
            Mesh = new BoxMesh { Size = new Vector3(e.SizeI * cell - 0.2f, h, e.SizeJ * cell - 0.2f) },
            MaterialOverride = _mat,
        };
        AddChild(block);
        block.GlobalPosition = e.Centre + new Vector3(0f, h * 0.5f - 0.2f, 0f);
        _blocks[e.Id] = block;
    }

    private void OnRemoved(in StructureRemoved e)
    {
        if (!_blocks.Remove(e.Id, out var block)) return;
        block.QueueFree();
    }
}
