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

    /// <summary>Names of <see cref="SpawnPoints"/> (F5.2; parallel array), used by mission spawn groups.</summary>
    public string[] SpawnPointIds { get; private set; } = System.Array.Empty<string>();

    /// <summary>Scatter radius of each spawn point, m (F5.2; parallel array).</summary>
    public float[] SpawnRadii { get; private set; } = System.Array.Empty<float>();

    public const float DefaultSpawnRadius = 8f;

    /// <summary>Index of the spawn point named <paramref name="id"/>, or −1.</summary>
    public int SpawnPointIndex(string id) => System.Array.IndexOf(SpawnPointIds, id);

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

    public void SetObjectives(Vector3? goal, float goalRadius, Vector3[]? spawnPoints, string[]? spawnIds = null, float[]? spawnRadii = null)
    {
        Goal = goal;
        GoalRadius = goalRadius;
        SpawnPoints = spawnPoints ?? System.Array.Empty<Vector3>();
        int n = SpawnPoints.Length;
        SpawnPointIds = new string[n];
        SpawnRadii = new float[n];
        for (int i = 0; i < n; i++)
        {
            SpawnPointIds[i] = spawnIds is not null && i < spawnIds.Length && !string.IsNullOrEmpty(spawnIds[i]) ? spawnIds[i] : $"spawn{i}";
            SpawnRadii[i] = spawnRadii is not null && i < spawnRadii.Length && spawnRadii[i] > 0f ? spawnRadii[i] : DefaultSpawnRadius;
        }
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
