namespace Bulwark.Presentation;

using System;
using Bulwark.Core;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Command View map overlays (F4.1, GDD §5.3), drawn over the world without depth test: enemy icons (near zoom) or a
/// density heatmap decal (far zoom), flow-field route arrows, turret range rings and barricade outlines. Visible
/// only while <see cref="Bootstrap.CommandViewActive"/>; <c>command_view.gd</c> sets <see cref="ViewDistance"/>.
/// Presentation only: reads sim services.
/// </summary>
public partial class CommandViewOverlay : Node3D
{
    /// <summary>At or above this camera distance the heatmap replaces the icons, m.</summary>
    [Export] public float HeatmapDistance { get; set; } = 120f;

    /// <summary>Route arrows every this many flow cells.</summary>
    [Export] public int ArrowStride { get; set; } = 4;

    public const int MaxIcons = 4096;
    public const float HeatCell = 4f;
    public const float HeatmapInterval = 0.2f;

    public float ViewDistance { get; set; } = 150f;

    public bool ShowRoutes { get; set; } = true;

    // Test/debug read-outs.
    public bool IconsVisible { get; private set; }
    public bool HeatmapVisible { get; private set; }
    public int IconCount { get; private set; }
    public int ArrowCount { get; private set; }
    public int ArrowGeneration { get; private set; } = -1;
    public int RingCount { get; private set; }
    public int HeatmapTotal => _density?.Total ?? 0;
    public int HeatmapMax => _density?.Max ?? 0;

    private EnemySim? _enemies;
    private SimWorld? _world;
    private GameClock? _clock;
    private EmplacementSim? _emplacements;
    private FobSim? _fob;
    private MultiMeshInstance3D _icons = null!;
    private MultiMeshInstance3D _arrows = null!;
    private MeshInstance3D _rings = null!;
    private MultiMeshInstance3D _heat = null!;
    private DensityGrid? _density;
    private float[] _heatBuffer = Array.Empty<float>();
    public const int MaxHeatCells = 8192;
    private float _heatTimer;
    private float[] _iconBuffer = Array.Empty<float>();
    private long _ringHash = long.MinValue;
    private int _builtForWorldVersion = -1;
    private bool _routesShown = true;

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _enemies);
        Bootstrap.Services.TryGet(out _world);
        Bootstrap.Services.TryGet(out _clock);
        Bootstrap.Services.TryGet(out _emplacements);
        Bootstrap.Services.TryGet(out _fob);

        // Round dot: a radial gradient (opaque centre → transparent edge).
        var dot = new GradientTexture2D
        {
            Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
            Gradient = new Gradient { Offsets = new[] { 0f, 0.55f, 0.75f }, Colors = new[] { Colors.White, Colors.White, new Color(1, 1, 1, 0) } },
        };
        var iconMat = new StandardMaterial3D
        {
            AlbedoTexture = dot,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            BillboardKeepScale = true,
            NoDepthTest = true,
            VertexColorUseAsAlbedo = true,
            RenderPriority = 10,
        };
        _icons = new MultiMeshInstance3D
        {
            Name = "EnemyIcons",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
                Mesh = new QuadMesh { Size = Vector2.One, Material = iconMat }, InstanceCount = MaxIcons, VisibleInstanceCount = 0,
            },
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        };
        AddChild(_icons);
        _iconBuffer = new float[MaxIcons * 16];

        var arrowMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
            AlbedoColor = new Color(1f, 0.68f, 0.2f, 0.85f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 5,
        };
        _arrows = new MultiMeshInstance3D
        {
            Name = "RouteArrows",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = ArrowMesh(arrowMat), InstanceCount = 0 },
        };
        AddChild(_arrows);

        _rings = new MeshInstance3D
        {
            Name = "Rings",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 6,
            },
        };
        AddChild(_rings);

        // Heatmap: one flat quad per occupied 4 m cell, coloured by density (a decal doesn't draw on Terrain3D's shader).
        var heatMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true, VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 4,
        };
        _heat = new MultiMeshInstance3D
        {
            Name = "Heatmap",
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
                Mesh = new PlaneMesh { Size = new Vector2(HeatCell, HeatCell), Material = heatMat }, InstanceCount = MaxHeatCells, VisibleInstanceCount = 0,
            },
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        };
        AddChild(_heat);
        _heatBuffer = new float[MaxHeatCells * 16];
        Visible = false;
    }

    private static ArrayMesh ArrowMesh(Material mat)
    {
        // A flat arrow pointing −Z, 3 m long, lying in XZ.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3[] v =
        {
            new(-0.25f, 0, 1.2f), new(0.25f, 0, 1.2f), new(0.25f, 0, -0.3f),
            new(-0.25f, 0, 1.2f), new(0.25f, 0, -0.3f), new(-0.25f, 0, -0.3f),
            new(-0.8f, 0, -0.3f), new(0.8f, 0, -0.3f), new(0f, 0, -1.6f),
        };
        foreach (var p in v) st.AddVertex(p);
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, mat);
        return mesh;
    }

    public override void _Process(double delta)
    {
        bool active = Bootstrap.CommandViewActive;
        Visible = active;
        if (!active || _world?.HeightField is not { } hf) return;
        EnsureHeatmap(hf);
        UpdateEnemies(hf, (float)delta);
        UpdateArrows(hf);
        UpdateRings(hf);
    }

    private void EnsureHeatmap(HeightField hf)
    {
        if (_density is not null && _builtForWorldVersion == _world!.Version) return;
        _builtForWorldVersion = _world!.Version;
        float w = hf.Spacing * (hf.Width - 1), d = hf.Spacing * (hf.Depth - 1);
        int cw = Math.Max(1, (int)MathF.Ceiling(w / HeatCell)), cd = Math.Max(1, (int)MathF.Ceiling(d / HeatCell));
        _density = new DensityGrid(hf.OriginX, hf.OriginZ, HeatCell, cw, cd);
        _heatTimer = 0f;
    }

    private void UpdateEnemies(HeightField hf, float dt)
    {
        var e = _enemies;
        bool far = ViewDistance >= HeatmapDistance;
        IconsVisible = !far;
        HeatmapVisible = far;
        _icons.Visible = !far;
        _heat.Visible = far;
        if (e is null) { _icons.Multimesh.VisibleInstanceCount = 0; IconCount = 0; return; }
        if (far)
        {
            _heatTimer -= dt;
            if (_heatTimer > 0f) return;
            _heatTimer = HeatmapInterval;
            var g = _density!;
            g.Clear();
            for (int i = 0; i < e.Count; i++)
            {
                var p = e.Position[e.ActiveSlot(i)];
                g.Add(p.X, p.Z);
            }
            WriteHeat(g, hf);
            _icons.Multimesh.VisibleInstanceCount = 0;
            IconCount = 0;
            return;
        }
        float alpha = _clock?.Alpha ?? 1f;
        float size = Math.Clamp(ViewDistance * 0.008f, 0.4f, 1.0f);
        int n = Math.Min(e.Count, MaxIcons);
        var buf = _iconBuffer;
        byte spitter = e.Types.TryGetTypeId("enemy.spitter", out byte sp) ? sp : (byte)255;
        for (int i = 0; i < n; i++)
        {
            int s = e.ActiveSlot(i);
            var p = e.PrevPosition[s].Lerp(e.Position[s], alpha);
            int o = i * 16;
            buf[o] = size; buf[o + 1] = 0; buf[o + 2] = 0; buf[o + 3] = p.X;
            buf[o + 4] = 0; buf[o + 5] = size; buf[o + 6] = 0; buf[o + 7] = p.Y + 1.5f;
            buf[o + 8] = 0; buf[o + 9] = 0; buf[o + 10] = size; buf[o + 11] = p.Z;
            bool isSpitter = e.TypeId[s] == spitter;
            buf[o + 12] = isSpitter ? 0.75f : 1f;
            buf[o + 13] = isSpitter ? 1f : 0.2f;
            buf[o + 14] = isSpitter ? 0.2f : 0.15f;
            buf[o + 15] = 1f;
        }
        var mm = _icons.Multimesh;
        if (n > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), buf);
        mm.VisibleInstanceCount = n;
        IconCount = n;
    }

    /// <summary>Number of heatmap quads drawn (occupied cells).</summary>
    public int HeatCells { get; private set; }

    private void WriteHeat(DensityGrid g, HeightField hf)
    {
        var buf = _heatBuffer;
        int k = 0;
        for (int j = 0; j < g.Depth && k < MaxHeatCells; j++)
            for (int i = 0; i < g.Width && k < MaxHeatCells; i++)
            {
                if (g.CountAt(i, j) == 0) continue;
                float l = g.Level(i, j);
                float x = g.OriginX + (i + 0.5f) * g.CellSize, z = g.OriginZ + (j + 0.5f) * g.CellSize;
                int o = k * 16;
                buf[o] = 1; buf[o + 1] = 0; buf[o + 2] = 0; buf[o + 3] = x;
                buf[o + 4] = 0; buf[o + 5] = 1; buf[o + 6] = 0; buf[o + 7] = hf.Sample(x, z) + 0.4f;
                buf[o + 8] = 0; buf[o + 9] = 0; buf[o + 10] = 1; buf[o + 11] = z;
                buf[o + 12] = 1f; buf[o + 13] = 0.05f + 0.3f * l; buf[o + 14] = 0.05f; buf[o + 15] = 0.3f + 0.6f * l;
                k++;
            }
        var mm = _heat.Multimesh;
        if (k > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), buf);
        mm.VisibleInstanceCount = k;
        HeatCells = k;
    }

    private void UpdateArrows(HeightField hf)
    {
        var flow = _world!.Flow;
        _arrows.Visible = ShowRoutes;
        if (flow is null || !ShowRoutes) { if (!ShowRoutes) _routesShown = false; return; }
        if (flow.Generation == ArrowGeneration && _routesShown) return;
        _routesShown = true;
        ArrowGeneration = flow.Generation;
        var g = flow.Grid;
        int stride = Math.Max(1, ArrowStride);
        var mm = _arrows.Multimesh;
        int cap = (g.Width / stride + 1) * (g.Depth / stride + 1);
        if (mm.InstanceCount < cap) mm.InstanceCount = cap;
        int k = 0;
        for (int j = stride / 2; j < g.Depth; j += stride)
            for (int i = stride / 2; i < g.Width; i += stride)
            {
                int c = g.Index(i, j);
                if (flow.Kind[c] != CellKind.Free) continue;
                float dx = flow.DirX[c], dz = flow.DirZ[c];
                if (dx * dx + dz * dz < 0.25f) continue;
                float x = g.CenterX(i), z = g.CenterZ(j);
                float yaw = MathF.Atan2(-dx, -dz);
                var t = new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), new Vector3(x, hf.Sample(x, z) + 0.6f, z));
                mm.SetInstanceTransform(k++, t);
            }
        mm.VisibleInstanceCount = k;
        ArrowCount = k;
    }

    private void UpdateRings(HeightField hf)
    {
        long hash = 17;
        if (_emplacements is not null)
            foreach (var em in _emplacements.All)
                hash = hash * 31 + em.Id * 7 + em.Tier * 3 + (em.Deployed ? 1 : 0);
        if (_fob is { Active: true }) hash = hash * 31 + (_fob.TurretDestroyed ? 2 : 1);
        if (hash == _ringHash) return;
        _ringHash = hash;
        var m = new ImmediateMesh();
        int rings = 0;
        bool any = false;
        void Begin()
        {
            if (any) return;
            m.SurfaceBegin(Mesh.PrimitiveType.Lines);
            any = true;
        }
        void Ring(Vector3 c, float r, Color col)
        {
            Begin();
            const int seg = 48;
            for (int s = 0; s < seg; s++)
            {
                float a0 = MathF.Tau * s / seg, a1 = MathF.Tau * (s + 1) / seg;
                var p0 = new Vector3(c.X + MathF.Cos(a0) * r, 0, c.Z + MathF.Sin(a0) * r);
                var p1 = new Vector3(c.X + MathF.Cos(a1) * r, 0, c.Z + MathF.Sin(a1) * r);
                m.SurfaceSetColor(col);
                m.SurfaceAddVertex(p0 with { Y = hf.Sample(p0.X, p0.Z) + 0.3f });
                m.SurfaceSetColor(col);
                m.SurfaceAddVertex(p1 with { Y = hf.Sample(p1.X, p1.Z) + 0.3f });
            }
            rings++;
        }
        void Rect(Vector3 c, float hx, float hz, Color col)
        {
            Begin();
            Vector3[] q = { new(c.X - hx, 0, c.Z - hz), new(c.X + hx, 0, c.Z - hz), new(c.X + hx, 0, c.Z + hz), new(c.X - hx, 0, c.Z + hz) };
            for (int s = 0; s < 4; s++)
            {
                var a = q[s];
                var b = q[(s + 1) % 4];
                m.SurfaceSetColor(col);
                m.SurfaceAddVertex(a with { Y = hf.Sample(a.X, a.Z) + 0.4f });
                m.SurfaceSetColor(col);
                m.SurfaceAddVertex(b with { Y = hf.Sample(b.X, b.Z) + 0.4f });
            }
        }
        if (_emplacements is not null)
        {
            float cell = _emplacements.CellSize;
            foreach (var em in _emplacements.All)
            {
                if (em.Stats.Kind == EmplacementKind.Turret)
                {
                    if (em.Deployed) Ring(em.Centre, em.TierStats.Range, new Color(0.45f, 0.95f, 1f, 0.8f));
                    Rect(em.Centre, em.SizeI * cell * 0.5f, em.SizeJ * cell * 0.5f, new Color(0.45f, 0.95f, 1f, 0.9f));
                }
                else
                {
                    Rect(em.Centre, em.SizeI * cell * 0.5f, em.SizeJ * cell * 0.5f, new Color(1f, 0.68f, 0.2f, 0.95f));
                }
            }
        }
        if (_fob is { Active: true, TurretDestroyed: false })
            Ring(_fob.Position, _fob.Stats.TurretRange, new Color(0.6f, 1f, 0.6f, 0.7f));
        if (any) m.SurfaceEnd();
        _rings.Mesh = any ? m : null;
        RingCount = rings;
    }
}
