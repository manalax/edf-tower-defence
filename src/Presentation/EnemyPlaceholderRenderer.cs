namespace Bulwark.Presentation;

using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// TEMPORARY swarm view for F2.1: one MultiMesh of plain boxes, interpolated between sim ticks and
/// rotated to each enemy's heading, uploaded in one bulk buffer per frame. F2.2 replaces it with
/// per-type MultiMeshes, VAT animation and chunked culling. Presentation only: reads <see cref="EnemySim"/>.
/// </summary>
public partial class EnemyPlaceholderRenderer : Node3D
{
    private const int Stride = 12;

    [Export] public Vector3 BoxSize { get; set; } = new(0.9f, 1.1f, 1.5f);
    [Export] public Color BodyColor { get; set; } = new(0.42f, 0.27f, 0.22f); // muted rust (GDD §13)

    private EnemySim? _enemies;
    private GameClock? _clock;
    private MultiMesh _multiMesh = null!;
    private float[] _buffer = System.Array.Empty<float>();

    public int VisibleCount { get; private set; }

    public double LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        Bootstrap.Services.TryGet(out _enemies);
        Bootstrap.Services.TryGet(out _clock);
        int capacity = _enemies?.Capacity ?? 1;
        _multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = BoxSize, Material = new StandardMaterial3D { AlbedoColor = BodyColor, Roughness = 0.9f } },
            InstanceCount = capacity,
            VisibleInstanceCount = 0,
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "Swarm",
            Multimesh = _multiMesh,
            CustomAabb = new Aabb(new Vector3(-2048, -512, -2048), new Vector3(4096, 2048, 4096)),
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
        });
        _buffer = new float[capacity * Stride];
    }

    public override void _Process(double delta)
    {
        if (_enemies is null) return;
        long start = Stopwatch.GetTimestamp();
        float alpha = _clock?.Alpha ?? 1f;
        int count = _enemies.Count;
        var buf = _buffer;
        for (int i = 0; i < count; i++)
        {
            int s = _enemies.ActiveSlot(i);
            var pos = _enemies.PrevPosition[s].Lerp(_enemies.Position[s], alpha);
            float yaw = _enemies.Heading[s];
            float c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
            // Rotation about Y (columns: X = (c, 0, −s), Y = up, Z = (s, 0, c)).
            int o = i * Stride;
            buf[o + 0] = c; buf[o + 1] = 0f; buf[o + 2] = sn; buf[o + 3] = pos.X;
            buf[o + 4] = 0f; buf[o + 5] = 1f; buf[o + 6] = 0f; buf[o + 7] = pos.Y;
            buf[o + 8] = -sn; buf[o + 9] = 0f; buf[o + 10] = c; buf[o + 11] = pos.Z;
        }
        if (count > 0 || _multiMesh.VisibleInstanceCount > 0)
        {
            RenderingServer.MultimeshSetBuffer(_multiMesh.GetRid(), buf);
            _multiMesh.VisibleInstanceCount = count;
        }
        VisibleCount = count;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
