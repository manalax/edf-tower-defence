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

    /// <summary>Bumped on every map change.</summary>
    public int Version { get; private set; }

    public void SetMap(HeightField? heightField, IStaticRaycaster? statics)
    {
        HeightField = heightField;
        Statics = statics;
        Version++;
    }

    public void Clear() => SetMap(null, null);
}
