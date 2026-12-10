namespace Bulwark.Presentation;

using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>
/// Draws the player projectile pool (ARCHITECTURE §6): one MultiMesh per projectile visual (tracer, missile,
/// laser bolt). Every frame it buckets live projectiles by <c>VisualId</c> into per-visual reused
/// <c>float[]</c> buffers and uploads each with a single <c>RenderingServer.MultimeshSetBuffer</c> call.
/// Positions are interpolated between the last two sim ticks with <see cref="GameClock.Alpha"/>; each
/// instance is stretched along its velocity. Presentation only: reads the pool, never writes it.
/// Player shots use cool colours (GDD §13).
/// </summary>
public partial class ProjectileRenderer : Node3D
{
    private const int Stride = 12; // 3x4 transform per instance

    /// <summary>Look of one projectile visual. Index = <c>VisualId</c>.</summary>
    private readonly record struct VisualSpec(string Name, float Length, float Width, Color Color, float Glow);

    private static readonly VisualSpec[] Visuals =
    {
        new("Tracer", 3.5f, 0.14f, new Color(0.45f, 0.95f, 1f), 3f),   // 0: rifle / MG
        new("Missile", 1.6f, 0.45f, new Color(0.85f, 0.92f, 1f), 2f),  // 1: multi-missile
        new("Laser", 9f, 0.22f, new Color(0.8f, 1f, 1f), 6f),           // 2: laser rifle
    };

    private ProjectilePool? _pool;
    private GameClock? _clock;
    private readonly MultiMesh[] _multiMeshes = new MultiMesh[Visuals.Length];
    private readonly float[][] _buffers = new float[Visuals.Length][];
    private readonly int[] _counts = new int[Visuals.Length];

    /// <summary>Instances drawn last frame, all visuals (test/debug).</summary>
    public int VisibleCount { get; private set; }

    /// <summary>Instances of one visual drawn last frame (test/debug).</summary>
    public int VisibleCountOf(int visualId) => visualId >= 0 && visualId < _counts.Length ? _counts[visualId] : 0;

    /// <summary>Time spent building and uploading the instance buffers last frame, ms (bench/debug).</summary>
    public double LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        // Interpolated manually from sim ticks every frame.
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        if (Bootstrap.Services.TryGet<PlayerProjectiles>(out var projectiles)) _pool = projectiles.Pool;
        Bootstrap.Services.TryGet(out _clock);
        int capacity = _pool?.Capacity ?? 1;

        for (int v = 0; v < Visuals.Length; v++)
        {
            var spec = Visuals[v];
            var material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = spec.Color,
                EmissionEnabled = true,
                Emission = spec.Color,
                EmissionEnergyMultiplier = spec.Glow,
            };
            _multiMeshes[v] = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new BoxMesh { Size = Vector3.One, Material = material },
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
            };
            AddChild(new MultiMeshInstance3D
            {
                Name = spec.Name,
                Multimesh = _multiMeshes[v],
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // Instances can be anywhere on the map; don't let the whole batch get frustum-culled.
                CustomAabb = new Aabb(new Vector3(-2048, -512, -2048), new Vector3(4096, 2048, 4096)),
                PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            });
            _buffers[v] = new float[capacity * Stride];
        }
    }

    public override void _Process(double delta)
    {
        if (_pool is null) return;
        long start = Stopwatch.GetTimestamp();
        float alpha = _clock?.Alpha ?? 1f;
        System.Array.Clear(_counts);

        int count = _pool.Count;
        for (int i = 0; i < count; i++)
        {
            int s = _pool.ActiveSlot(i);
            int v = _pool.VisualId[s];
            if (v >= Visuals.Length) v = 0;
            ref readonly var spec = ref Visuals[v];

            var pos = _pool.PrevPosition[s].Lerp(_pool.Position[s], alpha);
            var vel = _pool.Velocity[s];
            float speed = vel.Length();
            var z = speed > 1e-4f ? vel / speed : Vector3.Forward;
            var up = Mathf.Abs(z.Y) > 0.99f ? Vector3.Right : Vector3.Up;
            var x = up.Cross(z).Normalized();
            var y = z.Cross(x);
            x *= spec.Width;
            y *= spec.Width;
            z *= spec.Length;
            pos -= z * 0.5f; // the box is centred: put the head at the projectile

            var buf = _buffers[v];
            int o = _counts[v]++ * Stride;
            buf[o + 0] = x.X; buf[o + 1] = y.X; buf[o + 2] = z.X; buf[o + 3] = pos.X;
            buf[o + 4] = x.Y; buf[o + 5] = y.Y; buf[o + 6] = z.Y; buf[o + 7] = pos.Y;
            buf[o + 8] = x.Z; buf[o + 9] = y.Z; buf[o + 10] = z.Z; buf[o + 11] = pos.Z;
        }

        for (int v = 0; v < Visuals.Length; v++)
        {
            // Skip uploads for visuals that were and still are empty.
            if (_counts[v] == 0 && _multiMeshes[v].VisibleInstanceCount == 0) continue;
            RenderingServer.MultimeshSetBuffer(_multiMeshes[v].GetRid(), _buffers[v]);
            _multiMeshes[v].VisibleInstanceCount = _counts[v];
        }
        VisibleCount = count;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
