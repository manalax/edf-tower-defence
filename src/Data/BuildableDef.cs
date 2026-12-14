namespace Bulwark.Data;

using System.Collections.Generic;
using Bulwark.Sim.Td;
using Godot;

/// <summary>
/// Something that can be placed on the build grid (F3.3): footprint in 2 m cells and price. Placeholder test
/// footprints for now; F3.4's <c>EmplacementDef</c> takes over.
/// </summary>
[GlobalClass]
public partial class BuildableDef : DefBase
{
    public override string IdPrefix => "build.";

    [Export] public int FootprintX { get; set; } = 2;
    [Export] public int FootprintZ { get; set; } = 2;
    [Export] public int Cost { get; set; } = 100;

    /// <summary>Placeholder block height, m.</summary>
    [Export] public float Height { get; set; } = 2f;

    public BuildableStats ToStats() => new()
    {
        Id = Id, DisplayName = DisplayName, FootprintX = FootprintX, FootprintZ = FootprintZ, Cost = Cost, Height = Height,
    };

    protected override void ValidateFields(List<string> p)
    {
        if (FootprintX is < 1 or > 16) p.Add("FootprintX must be 1..16.");
        if (FootprintZ is < 1 or > 16) p.Add("FootprintZ must be 1..16.");
        if (Cost < 0) p.Add("Cost must be >= 0.");
        Positive(p, nameof(Height), Height);
    }
}
