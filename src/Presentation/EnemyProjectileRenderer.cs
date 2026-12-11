namespace Bulwark.Presentation;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>
/// Draws <see cref="EnemyProjectiles"/> (F2.7): one MultiMesh, up to the pool capacity, interpolated between sim
/// ticks, each glob stretched along its velocity for a trail look. Unshaded emissive acid green-yellow — the
/// enemy palette the player's own fire never uses (GDD §13). One bulk buffer upload per frame. Presentation only.
/// </summary>
public partial class EnemyProjectileRenderer : Node3D
{
    private const int Stride = 12;

    [Export] public Color GlobColor { get; set; } = new(0.75f, 1f, 0.15f);

    /// <summary>Glob radius, m (larger than physically needed so it reads, GDD §13).</summary>
    [Export] public float Size { get; set; } = 0.38f;

    /// <summary>Extra length per m/s of speed (trail).</summary>
    [Export] public float Stretch { get; set; } = 0.022f;

    private EnemyProjectiles? _pool;
    private GameClock? _clock;
    private MultiMesh? _mm;
    private float[] _buffer = Array.Empty<float>();

    public int VisibleInstances { get; private set; }

    public double LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        if (!Bootstrap.Services.TryGet(out _pool)) return;
        Bootstrap.Services.TryGet(out _clock);
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = GlobColor,
            EmissionEnabled = true,
            Emission = GlobColor,
            EmissionEnergyMultiplier = 3f,
        };
        var mesh = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 4, Material = material };
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = mesh,
            InstanceCount = _pool.Capacity,
            VisibleInstanceCount = 0,
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "Globs",
            Multimesh = _mm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        });
        _buffer = new float[_pool.Capacity * Stride];
    }

    public override void _Process(double delta)
    {
        var pool = _pool;
        if (pool is null || _mm is null) return;
        long start = Stopwatch.GetTimestamp();
        float alpha = _clock?.Alpha ?? 1f;
        int n = pool.Count;
        for (int i = 0; i < n; i++)
        {
            int s = pool.ActiveSlot(i);
            var pos = pool.PrevPosition[s].Lerp(pool.Position[s], alpha);
            var v = pool.Velocity[s];
            float speed = v.Length();
            var z = speed > 1e-3f ? v / speed : Vector3.Forward; // stretch axis
            var x = MathF.Abs(z.Y) < 0.99f ? Vector3.Up.Cross(z).Normalized() : Vector3.Right;
            var y = z.Cross(x);
            float w = Size * 2f, len = w + speed * Stretch;
            int o = i * Stride;
            _buffer[o + 0] = x.X * w; _buffer[o + 1] = y.X * w; _buffer[o + 2] = z.X * len; _buffer[o + 3] = pos.X;
            _buffer[o + 4] = x.Y * w; _buffer[o + 5] = y.Y * w; _buffer[o + 6] = z.Y * len; _buffer[o + 7] = pos.Y;
            _buffer[o + 8] = x.Z * w; _buffer[o + 9] = y.Z * w; _buffer[o + 10] = z.Z * len; _buffer[o + 11] = pos.Z;
        }
        if (n > 0) RenderingServer.MultimeshSetBuffer(_mm.GetRid(), _buffer);
        _mm.VisibleInstanceCount = n;
        VisibleInstances = n;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
