namespace Bulwark.Tests.Levels;

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Bulwark.Data;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>
/// F0.4 acceptance: the greybox map loads in under 5 s and HeightField.Sample matches the rendered
/// terrain within 0.1 m. "Rendered terrain" is checked two ways: against Terrain3D's own surface
/// height (the vertex data its mesh is displaced from) and against physics raycasts on Terrain3D's
/// collision, which is built from the same vertices with the same triangulation as LOD0.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GreyboxMapTest
{
    private const string ScenePath = "res://scenes/levels/greybox/greybox.tscn";
    private const string HeightFieldPath = "res://data/maps/greybox/heightfield.res";
    private const float PlayHalf = 150f;
    private const float Tolerance = 0.1f;
    private const uint TerrainLayerMask = 1;

    [TestCase]
    public async Task LoadsInUnderFiveSeconds()
    {
        var sw = Stopwatch.StartNew();
        // Ignore the resource cache so earlier tests can't make this artificially fast.
        var packed = (PackedScene)ResourceLoader.Load(ScenePath, "", ResourceLoader.CacheMode.IgnoreDeep);
        var heightField = ((HeightFieldData)ResourceLoader.Load(HeightFieldPath, "", ResourceLoader.CacheMode.IgnoreDeep)).ToHeightField();
        var runner = ISceneRunner.Load(packed.Instantiate(), autoFree: true);
        await runner.SimulateFrames(1);
        sw.Stop();

        GD.Print($"[F0.4] greybox load + first frame: {sw.Elapsed.TotalMilliseconds:F0} ms");
        AssertThat(heightField.Width).IsGreater(0);
        AssertThat(sw.Elapsed.TotalSeconds).IsLess(5.0);
    }

    [TestCase]
    public async Task HeightFieldMatchesTerrain3DSurface()
    {
        var runner = ISceneRunner.Load(ScenePath, autoFree: true);
        await runner.SimulateFrames(2);
        var hf = LoadHeightField();
        var data = TerrainData(runner);

        var rng = new Random(42);
        float maxError = 0f;
        for (int k = 0; k < 5000; k++)
        {
            float x = RandomIn(rng, -PlayHalf, PlayHalf);
            float z = RandomIn(rng, -PlayHalf, PlayHalf);
            float expected = data.Call("get_surface_height", new Vector3(x, 0, z)).AsSingle();
            maxError = MathF.Max(maxError, MathF.Abs(hf.Sample(x, z) - expected));
        }
        GD.Print($"[F0.4] max |Sample - Terrain3D.get_surface_height| = {maxError:F5} m");
        AssertThat(maxError).IsLess(Tolerance);
    }

    [TestCase]
    public async Task HeightFieldMatchesTerrainCollision()
    {
        var runner = ISceneRunner.Load(ScenePath, autoFree: true);
        await runner.SimulateFrames(10); // let Terrain3D build full collision
        var hf = LoadHeightField();
        var space = ((Node3D)runner.Scene()).GetWorld3D().DirectSpaceState;

        var rng = new Random(7);
        float maxError = 0f;
        int hits = 0;
        for (int k = 0; k < 2000; k++)
        {
            float x = RandomIn(rng, -PlayHalf, PlayHalf);
            float z = RandomIn(rng, -PlayHalf, PlayHalf);
            var query = PhysicsRayQueryParameters3D.Create(new Vector3(x, 500, z), new Vector3(x, -500, z), TerrainLayerMask);
            var hit = space.IntersectRay(query);
            if (hit.Count == 0) continue;
            hits++;
            float y = hit["position"].AsVector3().Y;
            maxError = MathF.Max(maxError, MathF.Abs(hf.Sample(x, z) - y));
        }
        GD.Print($"[F0.4] {hits}/2000 rays hit terrain collision; max |Sample - ray| = {maxError:F5} m");
        AssertThat(hits).IsEqual(2000);
        AssertThat(maxError).IsLess(Tolerance);
    }

    [TestCase]
    public async Task LayoutMatchesDesign()
    {
        var runner = ISceneRunner.Load(ScenePath, autoFree: true);
        await runner.SimulateFrames(1);
        var tree = ((Node)runner.Scene()).GetTree();
        var hf = LoadHeightField();

        var fob = (Node3D)tree.GetFirstNodeInGroup("fob");
        var spawns = tree.GetNodesInGroup("spawn_points");
        var zones = tree.GetNodesInGroup("build_zones");
        AssertThat(fob).IsNotNull();
        AssertThat(spawns.Count).IsEqual(3); // F5.2: north, west, east
        AssertThat(zones.Count).IsEqual(1);
        AssertThat(tree.GetNodesInGroup("static_obstacles").Count).IsGreaterEqual(5);

        // FOB about 40 m in from the south (+Z) edge; spawn on the north edge (north = -Z).
        AssertThat(PlayHalf - fob.GlobalPosition.Z).IsBetween(30f, 50f);
        var spawn = (Node3D)spawns[0];
        AssertThat(spawn.GlobalPosition.Z).IsLess(-PlayHalf + 20f);
        // Every spawn point is near a map edge (GDD §9.3), on the far side of the build zone, and on the terrain.
        foreach (var n in spawns)
        {
            var sp = ((Node3D)n).GlobalPosition;
            float edge = MathF.Min(PlayHalf - MathF.Abs(sp.X), PlayHalf - MathF.Abs(sp.Z));
            AssertThat(edge).IsLess(30f);
            AssertThat(sp.Z).IsLess(0f);
            AssertThat(MathF.Abs(sp.Y - hf.Sample(sp.X, sp.Z))).IsLess(Tolerance);
        }

        // Markers sit on the terrain, and the build zone is flat and between the spawn and the FOB.
        AssertThat(MathF.Abs(fob.GlobalPosition.Y - hf.Sample(fob.GlobalPosition.X, fob.GlobalPosition.Z))).IsLess(Tolerance);
        AssertThat(MathF.Abs(spawn.GlobalPosition.Y - hf.Sample(spawn.GlobalPosition.X, spawn.GlobalPosition.Z))).IsLess(Tolerance);
        var zone = (Node3D)zones[0];
        var size = zone.GetMeta("size").AsVector2();
        AssertThat(zone.GlobalPosition.Z).IsLess(fob.GlobalPosition.Z);
        AssertThat(zone.GlobalPosition.Z).IsGreater(spawn.GlobalPosition.Z);
        for (float dx = -size.X / 2; dx <= size.X / 2; dx += 4f)
            for (float dz = -size.Y / 2; dz <= size.Y / 2; dz += 4f)
                AssertThat(hf.SlopeDegrees(zone.GlobalPosition.X + dx, zone.GlobalPosition.Z + dz)).IsLess(2f);
    }

    /// <summary>F5.2: three named spawn points (north, west, east), each on free ground with a route to the FOB.</summary>
    [TestCase]
    public async Task SpawnPointsAreNamedAndReachable()
    {
        var runner = ISceneRunner.Load(ScenePath, autoFree: true);
        var world = Bulwark.Core.Bootstrap.Services.Get<SimWorld>();
        for (int i = 0; i < 600 && world.Flow is null; i++) await runner.SimulateFrames(1);
        AssertThat(world.Flow).IsNotNull();
        AssertThat(world.SpawnPointIds).ContainsExactlyInAnyOrder("north", "west", "east");
        var hf = LoadHeightField();
        for (int i = 0; i < world.SpawnPoints.Length; i++)
        {
            var p = world.SpawnPoints[i];
            GD.Print($"[F5.2] spawn '{world.SpawnPointIds[i]}' at ({p.X:F0}, {p.Z:F0}) terrain {hf.Sample(p.X, p.Z):F2} m, radius {world.SpawnRadii[i]}");
            AssertThat(world.Flow!.IsSolidAt(p.X, p.Z)).IsFalse();
            float d = world.Flow.Distance[world.Flow.Grid.IndexOf(p.X, p.Z)];
            AssertThat(float.IsFinite(d) && d < 1e6f).IsTrue();
        }
    }

    /// <summary>F5.3: objective markers (hive, rescue, cache) on free ground with a route to the FOB.</summary>
    [TestCase]
    public async Task ObjectiveMarkersAreReachable()
    {
        var runner = ISceneRunner.Load(ScenePath, autoFree: true);
        var world = Bulwark.Core.Bootstrap.Services.Get<SimWorld>();
        for (int i = 0; i < 600 && world.Flow is null; i++) await runner.SimulateFrames(1);
        AssertThat(world.Flow).IsNotNull();
        var hf = LoadHeightField();
        var ids = new[] { "hive_west", "rescue_ne", "cache_east" };
        foreach (var id in ids)
            if (world.ObjectiveMarkers.TryGetValue(id, out var q)) GD.Print($"[F5.3] marker '{id}' at ({q.X:F0}, {q.Z:F0}) terrain {hf.Sample(q.X, q.Z):F2} m");
        foreach (var id in ids)
        {
            AssertThat(world.ObjectiveMarkers.ContainsKey(id)).IsTrue();
            var p = world.ObjectiveMarkers[id];
            AssertThat(MathF.Abs(p.Y - hf.Sample(p.X, p.Z))).IsLess(Tolerance);
            AssertThat(world.Flow!.IsSolidAt(p.X, p.Z)).IsFalse();
            float d = world.Flow.Distance[world.Flow.Grid.IndexOf(p.X, p.Z)];
            AssertThat(float.IsFinite(d) && d < 1e6f).IsTrue();
        }
    }

    private static HeightField LoadHeightField() => GD.Load<HeightFieldData>(HeightFieldPath).ToHeightField();

    private static GodotObject TerrainData(ISceneRunner runner)
    {
        var terrain = ((Node)runner.Scene()).FindChild("Terrain3D", recursive: true, owned: false);
        AssertThat(terrain).IsNotNull();
        return terrain.Get("data").AsGodotObject();
    }

    private static float RandomIn(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);
}
