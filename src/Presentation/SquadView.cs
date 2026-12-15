namespace Bulwark.Presentation;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Squads;
using Godot;

/// <summary>
/// NPC squad visuals (F4.5; placeholder art): riflemen as MultiMeshes (body, head, rifle) interpolated with
/// <see cref="GameClock.Alpha"/>, facing their heading; a dead rifleman becomes a 5-part Jolt ragdoll (torso, head,
/// two legs, arm + rifle) flung with the death velocity, at most <see cref="MaxRagdolls"/> at once, fading after
/// 5 s. Presentation only: reads <see cref="SquadSim"/>.
/// </summary>
public partial class SquadView : Node3D
{
    public const int MaxRagdolls = 12;
    public const float RagdollLife = 6f;

    private SquadSim? _sim;
    private GameClock? _clock;
    private EventBus? _events;
    private MultiMeshInstance3D _body = null!, _head = null!, _rifle = null!;
    private readonly Queue<(Node3D Root, float Age)> _ragdolls = new();
    private readonly List<(Node3D Root, float Age)> _scratch = new();
    private StandardMaterial3D _cloth = null!, _skin = null!, _gun = null!;

    public int VisibleMembers { get; private set; }

    public int RagdollCount => _ragdolls.Count;

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _sim);
        Bootstrap.Services.TryGet(out _clock);
        _cloth = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.42f, 0.5f), Roughness = 0.9f };
        _skin = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.34f, 0.38f), EmissionEnabled = true, Emission = new Color(0.2f, 0.7f, 0.9f), EmissionEnergyMultiplier = 0.6f };
        _gun = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.13f) };
        int cap = _sim?.Capacity ?? 72;
        _body = Mm("Bodies", new CapsuleMesh { Radius = 0.3f, Height = 1.3f, Material = _cloth }, cap);
        _head = Mm("Heads", new SphereMesh { Radius = 0.17f, Height = 0.34f, Material = _skin }, cap);
        _rifle = Mm("Rifles", new BoxMesh { Size = new Vector3(0.08f, 0.1f, 0.9f), Material = _gun }, cap);
        if (Bootstrap.Services.TryGet(out _events)) _events.Subscribe<SquadMemberDied>(OnDied);
    }

    public override void _ExitTree() => _events?.Unsubscribe<SquadMemberDied>(OnDied);

    private MultiMeshInstance3D Mm(string name, Mesh mesh, int cap)
    {
        var mmi = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = cap, VisibleInstanceCount = 0 },
            CustomAabb = new Aabb(new Vector3(-1e4f, -1e3f, -1e4f), new Vector3(2e4f, 2e3f, 2e4f)),
        };
        AddChild(mmi);
        return mmi;
    }

    public override void _Process(double delta)
    {
        UpdateMembers();
        UpdateRagdolls((float)delta);
    }

    private void UpdateMembers()
    {
        var sim = _sim;
        if (sim is null) return;
        float alpha = _clock?.Alpha ?? 1f;
        int k = 0;
        for (int m = 0; m < sim.Capacity; m++)
        {
            if (!sim.Alive[m]) continue;
            var p = sim.PrevPosition[m].Lerp(sim.Position[m], alpha);
            var basis = Basis.FromEuler(new Vector3(0f, sim.Heading[m], 0f));
            _body.Multimesh.SetInstanceTransform(k, new Transform3D(basis, p + new Vector3(0, 0.95f, 0)));
            _head.Multimesh.SetInstanceTransform(k, new Transform3D(basis, p + new Vector3(0, 1.75f, 0)));
            _rifle.Multimesh.SetInstanceTransform(k, new Transform3D(basis, p + basis * new Vector3(0.28f, 1.25f, -0.35f)));
            k++;
        }
        _body.Multimesh.VisibleInstanceCount = k;
        _head.Multimesh.VisibleInstanceCount = k;
        _rifle.Multimesh.VisibleInstanceCount = k;
        VisibleMembers = k;
    }

    private void OnDied(in SquadMemberDied e)
    {
        while (_ragdolls.Count >= MaxRagdolls)
        {
            var (old, _) = _ragdolls.Dequeue();
            old.QueueFree();
        }
        var root = new Node3D { Name = "Ragdoll" };
        AddChild(root);
        float heading = 0f;
        if (_sim is not null && (uint)e.Member < (uint)_sim.Capacity) heading = _sim.Heading[e.Member];
        var basis = Basis.FromEuler(new Vector3(0f, heading, 0f));
        var v = e.Velocity + Vector3.Up * 2f;
        var torso = Part(root, new CapsuleShape3D { Radius = 0.28f, Height = 0.9f }, new CapsuleMesh { Radius = 0.28f, Height = 0.9f, Material = _cloth }, e.Position + new Vector3(0, 1.25f, 0), basis, 30f, v);
        var head = Part(root, new SphereShape3D { Radius = 0.17f }, new SphereMesh { Radius = 0.17f, Height = 0.34f, Material = _skin }, e.Position + new Vector3(0, 1.85f, 0), basis, 5f, v);
        var legL = Part(root, new CapsuleShape3D { Radius = 0.11f, Height = 0.85f }, new CapsuleMesh { Radius = 0.11f, Height = 0.85f, Material = _cloth }, e.Position + basis * new Vector3(-0.13f, 0.45f, 0), basis, 8f, v);
        var legR = Part(root, new CapsuleShape3D { Radius = 0.11f, Height = 0.85f }, new CapsuleMesh { Radius = 0.11f, Height = 0.85f, Material = _cloth }, e.Position + basis * new Vector3(0.13f, 0.45f, 0), basis, 8f, v);
        var arm = Part(root, new BoxShape3D { Size = new Vector3(0.12f, 0.12f, 0.9f) }, new BoxMesh { Size = new Vector3(0.12f, 0.12f, 0.9f), Material = _gun }, e.Position + basis * new Vector3(0.3f, 1.3f, -0.35f), basis, 4f, v);
        Pin(root, torso, head, e.Position + new Vector3(0, 1.7f, 0));
        Pin(root, torso, legL, e.Position + basis * new Vector3(-0.13f, 0.85f, 0));
        Pin(root, torso, legR, e.Position + basis * new Vector3(0.13f, 0.85f, 0));
        Pin(root, torso, arm, e.Position + basis * new Vector3(0.3f, 1.45f, 0));
        torso.AngularVelocity = new Vector3(v.Z, 0f, -v.X) * 0.4f;
        _ragdolls.Enqueue((root, 0f));
    }

    private static RigidBody3D Part(Node3D root, Shape3D shape, Mesh mesh, Vector3 at, Basis basis, float mass, Vector3 v)
    {
        var b = new RigidBody3D
        {
            Mass = mass,
            CollisionLayer = 0,
            CollisionMask = (1u << 0) | (1u << 1), // terrain + static props
            LinearVelocity = v,
            ContinuousCd = true,
        };
        b.AddChild(new CollisionShape3D { Shape = shape });
        b.AddChild(new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        root.AddChild(b);
        b.GlobalTransform = new Transform3D(basis, at);
        return b;
    }

    private static void Pin(Node3D root, RigidBody3D a, RigidBody3D b, Vector3 at)
    {
        var j = new PinJoint3D();
        root.AddChild(j);
        j.GlobalPosition = at;
        j.NodeA = j.GetPathTo(a);
        j.NodeB = j.GetPathTo(b);
    }

    private void UpdateRagdolls(float dt)
    {
        int n = _ragdolls.Count;
        _scratch.Clear();
        for (int i = 0; i < n; i++)
        {
            var (root, age) = _ragdolls.Dequeue();
            age += dt;
            if (age >= RagdollLife) { root.QueueFree(); continue; }
            if (age > RagdollLife - 1f)
            {
                // Freeze and sink into the ground over the last second (rigid bodies can't be scaled).
                foreach (var c in root.GetChildren())
                    if (c is RigidBody3D rb)
                    {
                        rb.Freeze = true;
                        rb.GlobalPosition -= Vector3.Up * 1.5f * dt;
                    }
            }
            _scratch.Add((root, age));
        }
        foreach (var r in _scratch) _ragdolls.Enqueue(r);
    }
}
