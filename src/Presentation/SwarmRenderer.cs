namespace Bulwark.Presentation;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Swarm renderer (F2.2, ARCHITECTURE §4.3). One MultiMesh per (enemy type × 64 m chunk), each with a tight
/// custom AABB so Godot frustum-culls whole chunks. Each frame it buckets live enemies by (type, chunk) in two
/// passes and uploads each bucket with one <c>RenderingServer.MultimeshSetBuffer</c> call. Instances are
/// interpolated between sim ticks (position, heading, walk phase) and animated on the GPU by the VAT shader;
/// <c>INSTANCE_CUSTOM</c> = (clip, phase, hit flash, tint). Presentation only: reads <see cref="EnemySim"/>.
/// </summary>
public partial class SwarmRenderer : Node3D
{
    public const float DefaultChunkSize = 64f;

    /// <summary>Chunk edge length, m (one MultiMesh + one buffer upload per non-empty type × chunk).</summary>
    [Export] public float ChunkSize { get; set; } = DefaultChunkSize;
    private const int InitialBucketCapacity = 64;
    private const int Stride = InstanceWriter.StrideWithCustom;

    [Export] public bool CastShadows { get; set; } = true;

    /// <summary>Diagnostic: draw with a plain vertex-colour material instead of the VAT shader.</summary>
    [Export] public bool DisableVat { get; set; }

    /// <summary>Diagnostic: draw a 24-vertex box instead of the enemy mesh (implies DisableVat).</summary>
    [Export] public bool DebugBoxMesh { get; set; }

    private sealed class Bucket
    {
        public MultiMesh? MultiMesh;
        public float[] Buffer = Array.Empty<float>();
        public int Capacity;
        public int Count;
        public int Cursor;
        public int PrevCount;
    }

    private sealed class TypeVisual
    {
        public Mesh? Mesh;
        public ShaderMaterial? Material;
        public float Stride = 1.6f;
        public float Scale = 1f;
    }

    private EnemySim? _enemies;
    private GameClock? _clock;
    private SimWorld? _world;
    private int _worldVersion = -1;
    private SwarmChunks? _chunks;
    private Bucket[] _buckets = Array.Empty<Bucket>();
    private TypeVisual[] _visuals = Array.Empty<TypeVisual>();
    private int[] _bucketOfEntry = Array.Empty<int>();
    private readonly List<int> _touched = new();
    private readonly List<int> _touchedNext = new();

    public int VisibleInstances { get; private set; }

    /// <summary>Buckets (type × chunk) holding at least one instance last frame.</summary>
    public int ActiveChunks { get; private set; }

    public double LastUpdateMs { get; private set; }

    /// <summary>Bucket (re)allocations so far (bench/debug: each one reallocates GPU instance storage).</summary>
    public int Reallocations { get; private set; }

    public SwarmChunks? Chunks => _chunks;

    public override void _Ready()
    {
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        Bootstrap.Services.TryGet(out _enemies);
        Bootstrap.Services.TryGet(out _clock);
        Bootstrap.Services.TryGet(out _world);
        if (_enemies is not null) _bucketOfEntry = new int[_enemies.Capacity];
        if (Bootstrap.Services.TryGet<DefCatalog>(out var catalog) && _enemies is not null) BuildVisuals(catalog, _enemies.Types);
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
        {
            stats.GetOrAdd("Swarm render", "chunks").Value = 0;
            stats.GetOrAdd("Swarm render", "update ms", "0.000");
        }
    }

    private void BuildVisuals(DefCatalog catalog, EnemyTypeTable types)
    {
        _visuals = new TypeVisual[types.Count];
        var shader = GD.Load<Shader>("res://assets/shaders/swarm_vat.gdshader");
        for (int t = 0; t < types.Count; t++)
        {
            var visual = new TypeVisual { Stride = types[t].StrideLength > 0f ? types[t].StrideLength : 1.6f };
            if (catalog.TryGet<EnemyDef>(types[t].Id, out var def) && def.VisualMesh is not null)
            {
                visual.Mesh = def.VisualMesh;
                visual.Scale = def.ModelScale;
                if (def.VatTexture is not null)
                {
                    var mat = new ShaderMaterial { Shader = shader };
                    mat.SetShaderParameter("vat_texture", def.VatTexture);
                    mat.SetShaderParameter("frame_count", def.VatFrames);
                    mat.SetShaderParameter("bite_frames", def.AttackFrames);
                    mat.SetShaderParameter("eye_color", def.EyeColor);
                    visual.Material = mat;
                }
            }
            visual.Mesh ??= new BoxMesh { Size = new Vector3(0.9f, 1.1f, 1.5f) };
            _visuals[t] = visual;
        }
    }

    /// <summary>(Re)builds the chunk grid over the current map; drops all buckets.</summary>
    private void EnsureChunks()
    {
        if (_world is null || _worldVersion == _world.Version) return;
        _worldVersion = _world.Version;
        foreach (var child in GetChildren()) child.QueueFree();
        _touched.Clear();
        var hf = _world.HeightField;
        _chunks = hf is not null
            ? new SwarmChunks(hf.OriginX, hf.OriginZ, hf.MaxX, hf.MaxZ, ChunkSize, hf.MinHeight, hf.MaxHeight + 3f, 2f)
            : new SwarmChunks(-512f, -512f, 512f, 512f, ChunkSize, -100f, 200f, 2f);
        _buckets = new Bucket[Math.Max(1, _visuals.Length) * _chunks.Count];
        for (int i = 0; i < _buckets.Length; i++) _buckets[i] = new Bucket();
    }

    private void Grow(int key, int needed)
    {
        var b = _buckets[key];
        int capacity = Math.Max(InitialBucketCapacity, b.Capacity);
        while (capacity < needed) capacity *= 2;
        if (b.MultiMesh is null)
        {
            int type = key / _chunks!.Count, chunk = key % _chunks.Count;
            var visual = _visuals.Length > type ? _visuals[type] : new TypeVisual { Mesh = new BoxMesh() };
            b.MultiMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = DebugBoxMesh ? new BoxMesh { Size = new Vector3(0.9f, 1.1f, 1.5f) } : visual.Mesh,
            };
            AddChild(new MultiMeshInstance3D
            {
                Name = $"Swarm_t{type}_c{chunk}",
                Multimesh = b.MultiMesh,
                MaterialOverride = DisableVat || DebugBoxMesh ? new StandardMaterial3D { VertexColorUseAsAlbedo = true } : visual.Material,
                CustomAabb = _chunks.AabbOf(chunk),
                CastShadow = CastShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            });
        }
        b.MultiMesh.InstanceCount = capacity; // reallocates GPU storage; only when a bucket first exceeds its peak
        Reallocations++;
        b.Buffer = new float[capacity * Stride];
        b.Capacity = capacity;
    }

    public override void _Process(double delta)
    {
        if (_enemies is null) return;
        long start = Stopwatch.GetTimestamp();
        EnsureChunks();
        var chunks = _chunks!;
        var e = _enemies;
        float alpha = _clock?.Alpha ?? 1f;
        float tickDt = (float)(_clock?.TickDelta ?? 1.0 / 30.0);
        int n = e.Count;

        // Pass 1: bucket keys and counts.
        foreach (int key in _touched) _buckets[key].Count = 0;
        _touchedNext.Clear();
        for (int i = 0; i < n; i++)
        {
            int s = e.ActiveSlot(i);
            var pos = e.Position[s];
            int key = e.TypeId[s] * chunks.Count + chunks.IndexOf(pos.X, pos.Z);
            if (key >= _buckets.Length) key %= chunks.Count; // types without visuals fall back to type 0's buckets
            _bucketOfEntry[i] = key;
            if (_buckets[key].Count++ == 0) _touchedNext.Add(key); // first instance this frame
        }

        // Grow buckets that need it and reset write cursors.
        foreach (int key in _touchedNext)
        {
            var b = _buckets[key];
            if (b.Count > b.Capacity) Grow(key, b.Count);
            b.Cursor = 0;
        }

        // Pass 2: write interpolated instances.
        for (int i = 0; i < n; i++)
        {
            int s = e.ActiveSlot(i);
            var b = _buckets[_bucketOfEntry[i]];
            var pos = e.PrevPosition[s].Lerp(e.Position[s], alpha);
            float yaw = InstanceWriter.LerpAngle(e.PrevHeading[s], e.Heading[s], alpha);
            var v = e.Velocity[s];
            int t = e.TypeId[s];
            float stride = t < _visuals.Length ? _visuals[t].Stride : 1.6f;
            float scale = t < _visuals.Length ? _visuals[t].Scale : 1f;
            float phase = e.AnimPhase[s] + MathF.Sqrt(v.X * v.X + v.Z * v.Z) * alpha * tickDt / stride;
            phase -= MathF.Floor(phase);
            float clip = 0f;
            if (e.State[s] == EnemyState.Attacking && e.AttackPhase[s] < 1f)
            {
                // Bite clip (F2.6): advance smoothly between ticks, clamped at the end of the clip.
                float clipLen = e.Types[e.TypeId[s]].AttackClipSeconds;
                clip = 1f;
                phase = MathF.Min(0.999f, e.AttackPhase[s] + (clipLen > 0f ? alpha * tickDt / clipLen : 0f));
            }
            var custom = new Vector4(clip, phase, e.HitFlash[s] / EnemySim.HitFlashSeconds, InstanceWriter.Jitter(e.NetId[s]));
            InstanceWriter.WriteYaw(b.Buffer.AsSpan(b.Cursor++ * Stride, Stride), pos, yaw, custom, scale);
        }

        // Upload this frame's buckets and blank the ones that just emptied.
        int active = 0;
        foreach (int key in _touched)
        {
            var b = _buckets[key];
            if (b.Count == 0 && b.MultiMesh is not null)
            {
                b.MultiMesh.VisibleInstanceCount = 0;
                b.PrevCount = 0;
            }
        }
        foreach (int key in _touchedNext)
        {
            var b = _buckets[key];
            RenderingServer.MultimeshSetBuffer(b.MultiMesh!.GetRid(), b.Buffer);
            b.MultiMesh.VisibleInstanceCount = b.Count;
            b.PrevCount = b.Count;
            active++;
        }
        _touched.Clear();
        _touched.AddRange(_touchedNext);

        VisibleInstances = n;
        ActiveChunks = active;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
        {
            stats.Find("Swarm render", "chunks")!.Value = active;
            stats.Find("Swarm render", "update ms")!.Value = LastUpdateMs;
        }
    }

    /// <summary>Instance counts per bucket for tests: (type, chunk, count, aabb).</summary>
    public List<(int Type, int Chunk, int Count, Aabb Bounds)> DebugBuckets()
    {
        var list = new List<(int, int, int, Aabb)>();
        if (_chunks is null) return list;
        for (int key = 0; key < _buckets.Length; key++)
            if (_buckets[key].MultiMesh is { VisibleInstanceCount: > 0 } mm)
                list.Add((key / _chunks.Count, key % _chunks.Count, mm.VisibleInstanceCount, _chunks.AabbOf(key % _chunks.Count)));
        return list;
    }

    /// <summary>Instance transform + custom data of one bucket entry, read back from the buffer (tests).</summary>
    public (Vector3 Origin, Vector4 Custom) DebugInstance(int type, int chunk, int index)
    {
        var b = _buckets[type * _chunks!.Count + chunk];
        int o = index * Stride;
        return (new Vector3(b.Buffer[o + 3], b.Buffer[o + 7], b.Buffer[o + 11]),
            new Vector4(b.Buffer[o + 12], b.Buffer[o + 13], b.Buffer[o + 14], b.Buffer[o + 15]));
    }
}
