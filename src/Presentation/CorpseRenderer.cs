namespace Bulwark.Presentation;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Sim.Corpses;
using Godot;

/// <summary>
/// Draws <see cref="CorpseSim"/> (F2.5): one MultiMesh per enemy type (≤ 532 instances, no chunking needed at
/// this count), interpolated between sim ticks, yawed and rolled onto the back. Uses the swarm VAT shader with
/// the type's one-frame dead pose, darkened, eyes off. Read-only presentation.
/// </summary>
public partial class CorpseRenderer : Node3D
{
    private const int Stride = 16;

    [Export] public bool CastShadows { get; set; } = true;

    /// <summary>Corpse albedo multiplier.</summary>
    [Export] public float Darken { get; set; } = 0.55f;

    private CorpseSim? _corpses;
    private GameClock? _clock;
    private MultiMeshInstance3D[] _layers = Array.Empty<MultiMeshInstance3D>();
    private float[][] _buffers = Array.Empty<float[]>();
    private int[] _counts = Array.Empty<int>();
    private float[] _scales = Array.Empty<float>();

    public int VisibleInstances { get; private set; }

    public double LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _corpses);
        Bootstrap.Services.TryGet(out _clock);
        if (_corpses is null || !Bootstrap.Services.TryGet<DefCatalog>(out var catalog)) return;
        var types = Bootstrap.Services.Get<Bulwark.Sim.Swarm.EnemySim>().Types;
        var shader = GD.Load<Shader>("res://assets/shaders/swarm_vat.gdshader");
        _layers = new MultiMeshInstance3D[types.Count];
        _buffers = new float[types.Count][];
        _counts = new int[types.Count];
        _scales = new float[types.Count];
        int cap = _corpses.Capacity;
        for (int t = 0; t < types.Count; t++)
        {
            Mesh mesh = new BoxMesh { Size = new Vector3(0.9f, 0.5f, 1.5f) };
            Material material = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.12f, 0.1f) };
            _scales[t] = 1f;
            if (catalog.TryGet<EnemyDef>(types[t].Id, out var def) && def.VisualMesh is not null && def.DeadVatTexture is not null)
            {
                mesh = def.VisualMesh;
                _scales[t] = def.ModelScale;
                var mat = new ShaderMaterial { Shader = shader };
                mat.SetShaderParameter("vat_texture", def.DeadVatTexture);
                mat.SetShaderParameter("frame_count", 1);
                mat.SetShaderParameter("eye_energy", 0f);
                mat.SetShaderParameter("darken", Darken);
                material = mat;
            }
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = mesh,
                InstanceCount = cap,
                VisibleInstanceCount = 0,
            };
            var node = new MultiMeshInstance3D
            {
                Name = $"Corpses_{types[t].Id}",
                Multimesh = mm,
                MaterialOverride = material,
                CastShadow = CastShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
            };
            AddChild(node);
            _layers[t] = node;
            _buffers[t] = new float[cap * Stride];
        }
    }

    public override void _Process(double delta)
    {
        var c = _corpses;
        if (c is null || _layers.Length == 0) return;
        long start = Stopwatch.GetTimestamp();
        float alpha = _clock?.Alpha ?? 1f;
        Array.Clear(_counts);
        for (int i = 0; i < c.Count; i++)
        {
            int s = c.ActiveSlot(i);
            int t = c.TypeId[s];
            var pos = c.PrevPosition[s].Lerp(c.Position[s], alpha);
            float yaw = InstanceWriter.LerpAngle(c.PrevYaw[s], c.Yaw[s], alpha);
            float roll = c.PrevRoll[s] + (c.Roll[s] - c.PrevRoll[s]) * alpha;
            var basis = (new Basis(Vector3.Up, yaw) * new Basis(Vector3.Back, roll)).Scaled(new Vector3(_scales[t], _scales[t], _scales[t])); // roll about the body's long axis
            var custom = new Vector4(0f, 0f, 0f, InstanceWriter.Jitter((uint)c.Seq[s]));
            InstanceWriter.WriteBasis(_buffers[t].AsSpan(_counts[t]++ * Stride, Stride), basis, pos, custom);
        }
        int visible = 0;
        for (int t = 0; t < _layers.Length; t++)
        {
            var mm = _layers[t].Multimesh;
            if (_counts[t] > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), _buffers[t]);
            mm.VisibleInstanceCount = _counts[t];
            visible += _counts[t];
        }
        VisibleInstances = visible;
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
