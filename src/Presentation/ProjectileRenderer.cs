namespace Bulwark.Presentation;

using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>
/// Draws the player projectile pool with one MultiMesh (ARCHITECTURE §6): every frame it writes all
/// live instances into one reused <c>float[]</c> and uploads it in a single
/// <c>RenderingServer.MultimeshSetBuffer</c> call. Positions are interpolated between the last two sim
/// ticks with <see cref="GameClock.Alpha"/>; each tracer is stretched along its velocity.
/// Presentation only: reads the pool, never writes it. Player shots are cyan (GDD §13).
/// </summary>
public partial class ProjectileRenderer : Node3D
{
    private const int Stride = 12; // 3x4 transform per instance

    [Export] public float TracerLength { get; set; } = 3.5f;
    [Export] public float TracerWidth { get; set; } = 0.14f;
    [Export] public Color TracerColor { get; set; } = new(0.45f, 0.95f, 1f);

    private ProjectilePool? _pool;
    private GameClock? _clock;
    private MultiMesh _multiMesh = null!;
    private MultiMeshInstance3D _instance = null!;
    private float[] _buffer = System.Array.Empty<float>();

    /// <summary>Instances drawn last frame (test/debug).</summary>
    public int VisibleCount { get; private set; }

    /// <summary>Time spent building and uploading the instance buffer last frame, ms (bench/debug).</summary>
    public double LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        // Interpolated manually from sim ticks every frame.
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        if (Bootstrap.Services.TryGet<PlayerProjectiles>(out var projectiles)) _pool = projectiles.Pool;
        Bootstrap.Services.TryGet(out _clock);
        int capacity = _pool?.Capacity ?? 1;

        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = TracerColor,
            EmissionEnabled = true,
            Emission = TracerColor,
            EmissionEnergyMultiplier = 3f,
        };
        _multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = Vector3.One, Material = material },
            InstanceCount = capacity,
            VisibleInstanceCount = 0,
        };
        _instance = new MultiMeshInstance3D
        {
            Name = "PlayerTracers",
            Multimesh = _multiMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // Instances can be anywhere on the map; don't let the whole batch get frustum-culled.
            CustomAabb = new Aabb(new Vector3(-2048, -512, -2048), new Vector3(4096, 2048, 4096)),
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
        };
        AddChild(_instance);
        _buffer = new float[capacity * Stride];
    }

    public override void _Process(double delta)
    {
        if (_pool is null) return;
        long start = Stopwatch.GetTimestamp();
        float alpha = _clock?.Alpha ?? 1f;
        int count = _pool.Count;
        var buf = _buffer;
        for (int i = 0; i < count; i++)
        {
            int s = _pool.ActiveSlot(i);
            var prev = _pool.PrevPosition[s];
            var pos = prev.Lerp(_pool.Position[s], alpha);
            var vel = _pool.Velocity[s];
            float speed = vel.Length();
            var z = speed > 1e-4f ? vel / speed : Vector3.Forward;
            var up = Mathf.Abs(z.Y) > 0.99f ? Vector3.Right : Vector3.Up;
            var x = up.Cross(z).Normalized();
            var y = z.Cross(x);
            x *= TracerWidth;
            y *= TracerWidth;
            z *= TracerLength;
            // The box is centred: shift back half a length so the tracer's head is at the projectile.
            pos -= z * 0.5f;

            int o = i * Stride;
            buf[o + 0] = x.X; buf[o + 1] = y.X; buf[o + 2] = z.X; buf[o + 3] = pos.X;
            buf[o + 4] = x.Y; buf[o + 5] = y.Y; buf[o + 6] = z.Y; buf[o + 7] = pos.Y;
            buf[o + 8] = x.Z; buf[o + 9] = y.Z; buf[o + 10] = z.Z; buf[o + 11] = pos.Z;
        }
        RenderingServer.MultimeshSetBuffer(_multiMesh.GetRid(), buf);
        _multiMesh.VisibleInstanceCount = count;
        VisibleCount = count;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
