namespace Bulwark.Presentation;

using System;
using Bulwark.Core;
using Bulwark.Sim.Td;
using Godot;

/// <summary>
/// Placeholder FOB turret visual (F3.1): a base and twin barrels at the sim turret position, turned to the sim aim
/// (smoothed), dark and drooping once destroyed. Presentation only: reads <see cref="FobSim"/>.
/// </summary>
public partial class FobView : Node3D
{
    private FobSim? _fob;
    private Node3D? _head;
    private Node3D? _barrels;
    private MeshInstance3D[] _meshes = Array.Empty<MeshInstance3D>();
    private bool _wrecked;
    private float _yaw, _pitch;

    public bool Wrecked => _wrecked;

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _fob);
        var metal = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.36f, 0.34f), Roughness = 0.6f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.13f, 0.13f) };
        var basis = Mesh(new CylinderMesh { TopRadius = 1.1f, BottomRadius = 1.3f, Height = 0.8f }, metal, new Vector3(0, 0.4f, 0));
        AddChild(basis);
        _head = new Node3D { Name = "Head", Position = new Vector3(0, 1.2f, 0) };
        AddChild(_head);
        _head.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.4f, 0.8f, 1.4f) }, metal, Vector3.Zero));
        _barrels = new Node3D { Name = "Barrels" };
        _head.AddChild(_barrels);
        _barrels.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.18f, 0.18f, 2.2f) }, dark, new Vector3(0.28f, 0.05f, -1.4f)));
        _barrels.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.18f, 0.18f, 2.2f) }, dark, new Vector3(-0.28f, 0.05f, -1.4f)));
        _meshes = new[] { basis, (MeshInstance3D)_head.GetChild(0), (MeshInstance3D)_barrels.GetChild(0), (MeshInstance3D)_barrels.GetChild(1) };
    }

    private static MeshInstance3D Mesh(Mesh mesh, Material mat, Vector3 pos) => new() { Mesh = mesh, MaterialOverride = mat, Position = pos };

    public override void _Process(double delta)
    {
        var fob = _fob;
        Visible = fob is { Active: true };
        if (fob is null || !fob.Active || _head is null || _barrels is null) return;
        GlobalPosition = fob.TurretPosition;
        bool wrecked = fob.TurretDestroyed || fob.Destroyed;
        if (wrecked != _wrecked) SetWrecked(wrecked);
        if (wrecked) return;
        float k = 1f - MathF.Exp(-(float)delta * 20f);
        _yaw += Mathf.Wrap(fob.TurretYaw - _yaw, -MathF.PI, MathF.PI) * k;
        _pitch += (fob.TurretPitch - _pitch) * k;
        _head.Rotation = new Vector3(0f, _yaw, 0f);
        _barrels.Rotation = new Vector3(_pitch, 0f, 0f);
    }

    private void SetWrecked(bool wrecked)
    {
        _wrecked = wrecked;
        var overlay = wrecked ? new StandardMaterial3D
        {
            AlbedoColor = new Color(0.02f, 0.02f, 0.02f, 0.65f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        } : null;
        foreach (var m in _meshes) m.MaterialOverlay = overlay;
        if (_barrels is not null) _barrels.Rotation = wrecked ? new Vector3(-0.5f, 0f, 0.15f) : Vector3.Zero;
    }
}
