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
        var (head, barrels, meshes) = TurretModel.Build(this);
        _head = head;
        _barrels = barrels;
        _meshes = meshes;
    }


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
        var overlay = wrecked ? TurretModel.WreckOverlay() : null;
        foreach (var m in _meshes) m.MaterialOverlay = overlay;
        if (_barrels is not null) _barrels.Rotation = wrecked ? new Vector3(-0.5f, 0f, 0.15f) : Vector3.Zero;
    }
}
