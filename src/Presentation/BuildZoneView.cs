namespace Bulwark.Presentation;

using Bulwark.Core;
using Bulwark.Sim.World;
using Godot;

/// <summary>Faint cyan outline of every build zone, draped on the terrain (F3.3). Rebuilt when the zones change.</summary>
public partial class BuildZoneView : Node3D
{
    private SimWorld? _world;
    private int _version = -1;
    private MeshInstance3D? _mesh;

    public int ZoneCount { get; private set; }

    /// <summary>Brighter outline (Command View, F4.1).</summary>
    public bool Highlight { get; set; }

    private bool _highlightApplied;

    public override void _Ready()
    {
        Bootstrap.Services.TryGet(out _world);
        _mesh = new MeshInstance3D
        {
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.45f, 0.95f, 1f, 0.45f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_mesh);
    }

    public override void _Process(double delta)
    {
        if (_mesh?.MaterialOverride is StandardMaterial3D zoneMat && Highlight != _highlightApplied)
        {
            _highlightApplied = Highlight;
            zoneMat.AlbedoColor = new Color(0.45f, 0.95f, 1f, Highlight ? 0.95f : 0.45f);
            zoneMat.NoDepthTest = Highlight;
        }
        if (_world is null || _mesh is null || _world.BuildZonesVersion == _version) return;
        _version = _world.BuildZonesVersion;
        var hf = _world.HeightField;
        var zones = _world.BuildZones;
        ZoneCount = zones.Length;
        if (hf is null || zones.Length == 0) { _mesh.Mesh = null; return; }
        var m = new ImmediateMesh();
        m.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var z in zones)
        {
            var a = z.Position;
            var corners = new[] { a, a + new Vector2(z.Size.X, 0), z.End, a + new Vector2(0, z.Size.Y), a };
            for (int k = 0; k < 4; k++)
            {
                var p0 = corners[k];
                var p1 = corners[k + 1];
                int steps = Mathf.Max(1, Mathf.CeilToInt(p0.DistanceTo(p1) / 2f));
                for (int s = 0; s < steps; s++)
                {
                    var q0 = p0.Lerp(p1, (float)s / steps);
                    var q1 = p0.Lerp(p1, (float)(s + 1) / steps);
                    m.SurfaceAddVertex(new Vector3(q0.X, hf.Sample(q0.X, q0.Y) + 0.15f, q0.Y));
                    m.SurfaceAddVertex(new Vector3(q1.X, hf.Sample(q1.X, q1.Y) + 0.15f, q1.Y));
                }
            }
        }
        m.SurfaceEnd();
        _mesh.Mesh = m;
    }
}
