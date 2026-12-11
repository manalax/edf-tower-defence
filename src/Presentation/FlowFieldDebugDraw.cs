namespace Bulwark.Presentation;

using System;
using Bulwark.Core;
using Bulwark.Sim.Flow;
using Bulwark.Sim.World;
using Godot;

public enum FlowDebugMode
{
    Off = 0,
    Arrows = 1,
    Heatmap = 2,
}

/// <summary>
/// Flow-field debug draw (F2.3, ARCHITECTURE §8; debug builds only). F4 cycles off → arrows → heatmap.
/// Draws cells within <see cref="Radius"/> of the camera as one coloured MultiMesh, 0.2 m above the terrain:
/// arrows along the direction field (cyan), static cells dark red, blocker cells orange, unreachable
/// magenta, goal cells green; the heatmap colours route length over the visible range (blue = closer to the
/// FOB → yellow = farther).
/// Read-only presentation; rebuilt when the camera moves > 4 m or the field generation changes.
/// </summary>
public partial class FlowFieldDebugDraw : Node3D
{
    [Export] public float Radius { get; set; } = 60f;

    [Export] public int MaxInstances { get; set; } = 3600;

    private const float Lift = 0.2f;

    private SimWorld? _world;
    private MultiMeshInstance3D? _arrows, _tiles;
    private float[] _buffer = Array.Empty<float>();
    private Vector3 _lastCamera = new(float.NaN, 0, 0);
    private int _lastGeneration = -1;
    private FlowDebugMode _lastMode = FlowDebugMode.Off;

    public FlowDebugMode Mode { get; set; } = FlowDebugMode.Off;

    /// <summary>Instances drawn last rebuild (tests).</summary>
    public int InstanceCount { get; private set; }

    public override void _Ready()
    {
        if (!OS.IsDebugBuild())
        {
            QueueFree();
            return;
        }
        Bootstrap.Services.TryGet(out _world);
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            DisableFog = true,
        };
        _arrows = MakeLayer(ArrowMesh(), material);
        _tiles = MakeLayer(new PlaneMesh { Size = new Vector2(1.8f, 1.8f) }, material);
        _buffer = new float[MaxInstances * 16];
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F4 })
        {
            Cycle();
            GetViewport().SetInputAsHandled();
        }
    }

    public void Cycle() => Mode = (FlowDebugMode)(((int)Mode + 1) % 3);

    public override void _Process(double delta)
    {
        if (_arrows is null || _tiles is null) return;
        var flow = _world?.Flow;
        var camera = GetViewport().GetCamera3D();
        if (Mode == FlowDebugMode.Off || flow is null || camera is null)
        {
            if (_lastMode != FlowDebugMode.Off || InstanceCount != 0) Hide(FlowDebugMode.Off);
            return;
        }
        var cam = camera.GlobalPosition;
        bool moved = float.IsNaN(_lastCamera.X) || new Vector2(cam.X - _lastCamera.X, cam.Z - _lastCamera.Z).LengthSquared() > 16f;
        if (!moved && flow.Generation == _lastGeneration && Mode == _lastMode) return;
        _lastCamera = cam;
        _lastGeneration = flow.Generation;
        _lastMode = Mode;
        Rebuild(flow, cam);
    }

    private void Hide(FlowDebugMode mode)
    {
        _arrows!.Multimesh.VisibleInstanceCount = 0;
        _tiles!.Multimesh.VisibleInstanceCount = 0;
        InstanceCount = 0;
        _lastMode = mode;
        _lastGeneration = -1;
    }

    private void Rebuild(FlowFieldSnapshot flow, Vector3 cam)
    {
        var g = flow.Grid;
        var hf = _world!.HeightField;
        int ri = (int)MathF.Ceiling(Radius * g.InvCellSize);
        int ci = g.ColumnOf(cam.X), cj = g.RowOf(cam.Z);
        float r2 = Radius * Radius;
        // Heatmap scale: the route-length range of the visible cells (whole-map scaling washes out locally).
        float minT = float.MaxValue, maxT = 0f;
        for (int j = Math.Max(0, cj - ri); j <= Math.Min(g.Depth - 1, cj + ri); j++)
            for (int i = Math.Max(0, ci - ri); i <= Math.Min(g.Width - 1, ci + ri); i++)
            {
                float t = flow.Distance[g.Index(i, j)];
                if (float.IsPositiveInfinity(t)) continue;
                minT = MathF.Min(minT, t);
                maxT = MathF.Max(maxT, t);
            }
        float spanT = MathF.Max(maxT - minT, 1f);
        int arrows = 0, tiles = 0;

        // Two passes over the same cells: arrows first (front of buffer), tiles after (back of buffer).
        var arrowData = _arrows!.Multimesh;
        var tileData = _tiles!.Multimesh;
        Span<float> rec = stackalloc float[20];
        for (int pass = 0; pass < 2; pass++)
        {
            int written = 0;
            for (int j = Math.Max(0, cj - ri); j <= Math.Min(g.Depth - 1, cj + ri); j++)
            {
                for (int i = Math.Max(0, ci - ri); i <= Math.Min(g.Width - 1, ci + ri); i++)
                {
                    if (written >= MaxInstances) break;
                    float x = g.CenterX(i), z = g.CenterZ(j);
                    if ((x - cam.X) * (x - cam.X) + (z - cam.Z) * (z - cam.Z) > r2) continue;
                    int c = g.Index(i, j);
                    byte kind = flow.Kind[c];
                    float t = flow.Distance[c];
                    bool arrow = Mode == FlowDebugMode.Arrows && kind == CellKind.Free && t > 0f && !float.IsPositiveInfinity(t);
                    if ((pass == 0) != arrow) continue;
                    Color color = kind switch
                    {
                        CellKind.Static => new Color(0.55f, 0.05f, 0.05f, 0.85f),
                        CellKind.Blocker => new Color(1f, 0.55f, 0.1f, 0.9f),
                        _ when float.IsPositiveInfinity(t) => new Color(0.9f, 0.1f, 0.9f, 0.7f),
                        _ when t == 0f => new Color(0.2f, 0.9f, 0.3f, 0.7f),
                        _ when arrow => new Color(0.3f, 0.95f, 1f, 0.9f),
                        _ => Heat((t - minT) / spanT),
                    };
                    float y = (hf?.Sample(x, z) ?? 0f) + Lift;
                    float yaw = arrow ? MathF.Atan2(-flow.DirX[c], -flow.DirZ[c]) : 0f;
                    InstanceWriter.WriteYaw(rec[..16], new Vector3(x, y, z), yaw, Vector4.Zero);
                    // MultiMesh with colours and no custom data: 12 transform floats + 4 colour floats.
                    int o = written * 16;
                    rec[..12].CopyTo(_buffer.AsSpan(o, 12));
                    _buffer[o + 12] = color.R;
                    _buffer[o + 13] = color.G;
                    _buffer[o + 14] = color.B;
                    _buffer[o + 15] = color.A;
                    written++;
                }
            }
            var mm = pass == 0 ? arrowData : tileData;
            if (written > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), _buffer);
            mm.VisibleInstanceCount = written;
            if (pass == 0) arrows = written;
            else tiles = written;
        }
        InstanceCount = arrows + tiles;
    }

    private static Color Heat(float f)
    {
        f = Math.Clamp(f, 0f, 1f);
        // Linear colour space: keep components low for saturated blues; opaque so the white ground can't wash it out.
        return new Color(f * f, 0.02f + 0.6f * f * f, 0.6f * (1f - f) * (1f - f), 1f);
    }

    private MultiMeshInstance3D MakeLayer(Mesh mesh, Material material)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = MaxInstances,
            VisibleInstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Multimesh = mm,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        };
        AddChild(node);
        return node;
    }

    /// <summary>A flat arrow pointing −Z (Godot forward), 1.6 m long.</summary>
    private static ArrayMesh ArrowMesh()
    {
        var v = new Vector3[]
        {
            new(-0.15f, 0, 0.8f), new(0.15f, 0, 0.8f), new(0.15f, 0, -0.1f),
            new(-0.15f, 0, 0.8f), new(0.15f, 0, -0.1f), new(-0.15f, 0, -0.1f),
            new(-0.45f, 0, -0.1f), new(0.45f, 0, -0.1f), new(0, 0, -0.8f),
        };
        var colors = new Color[v.Length];
        Array.Fill(colors, Colors.White);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
