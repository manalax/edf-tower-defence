namespace Bulwark.Sim.World;

using Godot;

/// <summary>Ray queries against static level geometry (props, FOB) for the sim, behind an interface so
/// sim code stays engine-free and testable. The game implementation wraps Godot physics.</summary>
public interface IStaticRaycaster
{
    /// <returns>True and the nearest hit if the segment hits static geometry.</returns>
    bool Raycast(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal);
}

/// <summary>
/// The currently loaded map as the sim sees it (service). Level scenes fill it in through
/// <c>MapRuntime</c> and clear it when they unload. Either part may be null (no map loaded).
/// </summary>
public sealed class SimWorld
{
    public HeightField? HeightField { get; private set; }

    public IStaticRaycaster? Statics { get; private set; }

    /// <summary>Where enemies are heading: the FOB (null = no goal; enemies idle).</summary>
    public Vector3? Goal { get; private set; }

    /// <summary>Enemies within this XZ distance of <see cref="Goal"/> have arrived, m.</summary>
    public float GoalRadius { get; private set; }

    /// <summary>Map enemy spawn points (GDD §9.3).</summary>
    public Vector3[] SpawnPoints { get; private set; } = System.Array.Empty<Vector3>();

    /// <summary>The published ground flow field for the Small size class (F2.3); null until the first solve
    /// of the current map finishes. Swapped by <c>FlowFieldService</c> on the main thread.</summary>
    public Bulwark.Sim.Flow.FlowFieldSnapshot? Flow { get; private set; }

    public void SetFlowField(Bulwark.Sim.Flow.FlowFieldSnapshot? flow) => Flow = flow;

    /// <summary>Build zones (F3.3, GDD §6.2): axis-aligned XZ rectangles from the level's markers.</summary>
    public Rect2[] BuildZones { get; private set; } = System.Array.Empty<Rect2>();

    /// <summary>Bumped whenever <see cref="BuildZones"/> changes.</summary>
    public int BuildZonesVersion { get; private set; }

    public void SetBuildZones(Rect2[]? zones)
    {
        BuildZones = zones ?? System.Array.Empty<Rect2>();
        BuildZonesVersion++;
    }

    /// <summary>Bumped on every map change.</summary>
    public int Version { get; private set; }

    public void SetMap(HeightField? heightField, IStaticRaycaster? statics)
    {
        HeightField = heightField;
        Statics = statics;
        Version++;
    }

    public void SetObjectives(Vector3? goal, float goalRadius, Vector3[]? spawnPoints)
    {
        Goal = goal;
        GoalRadius = goalRadius;
        SpawnPoints = spawnPoints ?? System.Array.Empty<Vector3>();
        Version++;
    }

    public void Clear()
    {
        SetMap(null, null);
        SetObjectives(null, 0f, null);
        SetBuildZones(null);
        Flow = null;
    }
}
