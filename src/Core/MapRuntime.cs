namespace Bulwark.Core;

using System.Collections.Generic;
using Bulwark.Data;
using Bulwark.Sim.Flow;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Godot-side bridge for a level: on ready it gives the sim the map's baked heightfield and a raycaster
/// for static props (<see cref="SimWorld"/>); on exit it clears them. Lives in each level scene.
/// </summary>
public partial class MapRuntime : Node
{
    /// <summary>Physics layer 2 "static_world".</summary>
    public const uint StaticWorldMask = 1u << 1;

    [Export] public HeightFieldData? HeightField { get; set; }

    /// <summary>Enemies within this distance of the FOB have arrived, m (bunker half-diagonal ≈ 11 m + margin).</summary>
    [Export] public float GoalRadius { get; set; } = 14f;

    private SimWorld? _world;

    public override void _Ready()
    {
        if (!Bootstrap.Services.TryGet(out _world)) return;
        var hf = HeightField?.ToHeightField();
        if (hf is null) GD.PushWarning($"MapRuntime '{GetPath()}' has no HeightField; projectiles won't hit terrain.");
        var parent = GetParent<Node>();
        var raycaster = new PhysicsStaticRaycaster(GetViewport().World3D, CollectStaticBoxes(parent));
        _world.SetMap(hf, raycaster);

        // Objectives from the level's marker groups (F3/F5 move these into MissionDef).
        Vector3? goal = null;
        var spawns = new List<Vector3>();
        var spawnIds = new List<string>();
        var spawnRadii = new List<float>();
        CollectMarkers(parent, ref goal, spawns, spawnIds, spawnRadii);
        if (goal is null) GD.PushWarning($"MapRuntime '{GetPath()}': no node in group 'fob'; enemies will idle.");
        _world.SetObjectives(goal, GoalRadius, spawns.ToArray(), spawnIds.ToArray(), spawnRadii.ToArray());
        var objectives = new Dictionary<string, Vector3>();
        CollectObjectiveMarkers(parent, objectives);
        _world.SetObjectiveMarkers(objectives);
        var zones = new List<Rect2>();
        CollectBuildZones(parent, zones);
        _world.SetBuildZones(zones.ToArray());

        // Ground flow field (F2.3): rasterize static collision into the cost field at load; solve on a worker.
        if (hf is not null && goal is { } g && Bootstrap.Services.TryGet(out FlowFieldService? flow))
        {
            var cost = new CostField(FlowGrid.Over(hf));
            RasterizeStatics(parent, cost, FlowFieldService.SmallClearance);
            flow.SetMap(cost, g.X, g.Z, GoalRadius);
        }
    }

    public override void _ExitTree()
    {
        if (Bootstrap.Services.TryGet(out FlowFieldService? flow)) flow.ClearMap();
        _world?.Clear();
    }

    /// <summary>Static-world collision shapes into the cost field: exact boxes (Y-rotated) and cylinders,
    /// world AABBs for anything else.</summary>
    private static void RasterizeStatics(Node node, CostField cost, float erode)
    {
        if (node is CollisionShape3D { Shape: { } shape } cs && cs.GetParent() is StaticBody3D body && (body.CollisionLayer & StaticWorldMask) != 0)
        {
            var xf = cs.GlobalTransform;
            switch (shape)
            {
                case BoxShape3D box:
                    cost.RasterizeBox(xf, box.Size, erode);
                    break;
                case CylinderShape3D cyl when Mathf.Abs(xf.Basis.Y.Normalized().Y) > 0.999f:
                    float scale = new Vector2(xf.Basis.X.X, xf.Basis.X.Z).Length();
                    cost.RasterizeCircle(xf.Origin.X, xf.Origin.Z, cyl.Radius * scale, erode, (xf * shape.GetDebugMesh().GetAabb()).End.Y);
                    break;
                default:
                    cost.RasterizeAabb(xf * shape.GetDebugMesh().GetAabb(), erode);
                    break;
            }
        }
        foreach (var child in node.GetChildren()) RasterizeStatics(child, cost, erode);
    }

    /// <summary>Objective markers (F5.3): group <c>objective_markers</c>, id from meta <c>objective_id</c>.</summary>
    private static void CollectObjectiveMarkers(Node node, Dictionary<string, Vector3> markers)
    {
        if (node is Node3D n3 && n3.IsInGroup("objective_markers"))
            markers[n3.HasMeta("objective_id") ? n3.GetMeta("objective_id").AsString() : n3.Name.ToString().ToLowerInvariant()] = n3.GlobalPosition;
        foreach (var child in node.GetChildren()) CollectObjectiveMarkers(child, markers);
    }

    /// <summary>Spawn points (F5.2): group <c>spawn_points</c>; name from meta <c>spawn_id</c> (else the lowercase
    /// node name), scatter radius from meta <c>spawn_radius</c> (else <see cref="SimWorld.DefaultSpawnRadius"/>).</summary>
    private static void CollectMarkers(Node node, ref Vector3? goal, List<Vector3> spawns, List<string> ids, List<float> radii)
    {
        if (node is Node3D n3)
        {
            if (goal is null && n3.IsInGroup("fob")) goal = n3.GlobalPosition;
            if (n3.IsInGroup("spawn_points"))
            {
                spawns.Add(n3.GlobalPosition);
                ids.Add(n3.HasMeta("spawn_id") ? n3.GetMeta("spawn_id").AsString() : n3.Name.ToString().ToLowerInvariant());
                radii.Add(n3.HasMeta("spawn_radius") ? (float)n3.GetMeta("spawn_radius").AsDouble() : SimWorld.DefaultSpawnRadius);
            }
        }
        foreach (var child in node.GetChildren()) CollectMarkers(child, ref goal, spawns, ids, radii);
    }

    /// <summary>Build zones (F3.3): nodes in group <c>build_zones</c>, centred on the node, size from <c>meta size</c> (XZ, m).</summary>
    private static void CollectBuildZones(Node node, List<Rect2> zones)
    {
        if (node is Node3D n3 && n3.IsInGroup("build_zones") && n3.HasMeta("size"))
        {
            var size = n3.GetMeta("size").AsVector2();
            var p = n3.GlobalPosition;
            zones.Add(new Rect2(p.X - size.X * 0.5f, p.Z - size.Y * 0.5f, size));
        }
        foreach (var child in node.GetChildren()) CollectBuildZones(child, zones);
    }

    /// <summary>World boxes around every collision shape of static bodies on the static_world layer.</summary>
    private static List<Aabb> CollectStaticBoxes(Node root)
    {
        var boxes = new List<Aabb>();
        Walk(root, boxes);
        return boxes;
    }

    private static void Walk(Node node, List<Aabb> boxes)
    {
        if (node is CollisionShape3D { Shape: { } shape } cs && cs.GetParent() is StaticBody3D body && (body.CollisionLayer & StaticWorldMask) != 0)
        {
            var local = shape.GetDebugMesh().GetAabb();
            boxes.Add((cs.GlobalTransform * local).Grow(0.25f));
        }
        foreach (var child in node.GetChildren()) Walk(child, boxes);
    }
}

/// <summary>Static-prop raycasts through Godot physics, pre-filtered by <see cref="StaticAabbFilter"/>.</summary>
public sealed class PhysicsStaticRaycaster : IStaticRaycaster
{
    private readonly World3D _world;
    private readonly StaticAabbFilter _filter;
    private readonly PhysicsRayQueryParameters3D _query = new() { CollisionMask = MapRuntime.StaticWorldMask };

    public PhysicsStaticRaycaster(World3D world, IEnumerable<Aabb> staticBoxes)
    {
        _world = world;
        _filter = new StaticAabbFilter(staticBoxes);
    }

    public int BoxCount => _filter.Count;

    /// <summary>Segments tested / segments that needed a physics raycast (bench/debug).</summary>
    public long Tests { get; private set; }

    public long PhysicsRays { get; private set; }

    public bool Raycast(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = default;
        Tests++;
        if (!_filter.SegmentMayHit(from, to)) return false; // the common case: no allocation
        PhysicsRays++;
        _query.From = from;
        _query.To = to;
        var hit = _world.DirectSpaceState.IntersectRay(_query);
        if (hit.Count == 0) return false;
        point = hit["position"].AsVector3();
        normal = hit["normal"].AsVector3();
        return true;
    }
}
