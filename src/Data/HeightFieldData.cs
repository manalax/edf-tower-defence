namespace Bulwark.Data;

using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Baked terrain heights for one map, saved as a binary <c>.res</c> under <c>/data/maps/</c>.
/// Produced from the map's Terrain3D data by <c>scripts/tools/bake_heightfield.gd</c>;
/// the sim never reads Terrain3D directly (ARCHITECTURE §12). Re-bake after sculpting.
/// </summary>
[GlobalClass]
public partial class HeightFieldData : Resource
{
    /// <summary>World X/Z of vertex (0, 0).</summary>
    [Export] public Vector2 Origin { get; set; }

    [Export] public float Spacing { get; set; } = 1f;

    /// <summary>Vertex count along X.</summary>
    [Export] public int Width { get; set; }

    /// <summary>Vertex count along Z.</summary>
    [Export] public int Depth { get; set; }

    /// <summary>Row-major heights, index = j * Width + i (j along +Z).</summary>
    [Export] public float[] Heights { get; set; } = System.Array.Empty<float>();

    /// <summary>Path of the Terrain3D data directory this was baked from (informational).</summary>
    [Export] public string SourceTerrain { get; set; } = "";

    /// <summary>Creates the sim-side height field. The array is copied so the resource stays independent.</summary>
    public HeightField ToHeightField() =>
        new(Origin.X, Origin.Y, Spacing, Width, Depth, (float[])Heights.Clone());
}
