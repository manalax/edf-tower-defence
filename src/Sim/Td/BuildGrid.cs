namespace Bulwark.Sim.Td;

using System;
using System.Collections.Generic;
using Bulwark.Sim.Flow;
using Bulwark.Sim.World;
using Godot;

/// <summary>Placement tunables (pure copy of <c>BuildRulesDef</c>, F3.3).</summary>
public readonly record struct BuildRules
{
    public float MaxSlopeDegrees { get; init; }
    public float MaxHeightSpread { get; init; }

    public static BuildRules Default => new() { MaxSlopeDegrees = 15f, MaxHeightSpread = 1.5f };
}

public enum EmplacementKind : byte
{
    Turret = 0,
    Barricade = 1,
}

/// <summary>Per-tier emplacement numbers (F3.4; tier I = index 0).</summary>
public readonly record struct EmplacementTier
{
    /// <summary>Points to reach this tier from the previous one (0 for tier I).</summary>
    public int UpgradeCost { get; init; }
    public float Hp { get; init; }
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }
    public float Range { get; init; }
    public float FireInterval { get; init; }
    public float Damage { get; init; }
    public float ProjectileSpeed { get; init; }

    /// <summary>Random cone half-angle per shot, rad.</summary>
    public float Spread { get; init; }

    public float Impulse { get; init; }
}

/// <summary>A placeable emplacement (pure copy of <c>EmplacementDef</c>, F3.3/F3.4).</summary>
public readonly record struct EmplacementStats
{
    public string Id { get; init; }
    public string DisplayName { get; init; }
    public EmplacementKind Kind { get; init; }
    public int FootprintX { get; init; }
    public int FootprintZ { get; init; }
    public int Cost { get; init; }
    public float Height { get; init; }
    public float DeploySeconds { get; init; }

    /// <summary>Flow-field breach cost per footprint cell, m (F3.5).</summary>
    public float BreachCost { get; init; }

    /// <summary>Tiers I..III (null in grid-only tests).</summary>
    public EmplacementTier[]? Tiers { get; init; }

    public int TierCount => Tiers?.Length ?? 0;
}

/// <summary>Emplacements by a compact index (sorted by string id, like <c>EnemyTypeTable</c>).</summary>
public sealed class EmplacementTable
{
    private readonly EmplacementStats[] _items;

    public EmplacementTable(IEnumerable<EmplacementStats> items)
    {
        var list = new List<EmplacementStats>(items);
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        _items = list.ToArray();
    }

    public int Count => _items.Length;

    public ref readonly EmplacementStats this[int index] => ref _items[index];

    public int IndexOf(string id)
    {
        for (int i = 0; i < _items.Length; i++)
            if (_items[i].Id == id) return i;
        return -1;
    }
}

public enum PlacementReason : byte
{
    Ok = 0,
    OutOfBounds = 1,
    OutsideZone = 2,
    Blocked = 3,
    Overlap = 4,
    TooSteep = 5,
    Uneven = 6,
    Occupied = 7,

    /// <summary>Set by <see cref="BuildService"/>, not the grid.</summary>
    NotEnoughPoints = 8,
}

/// <summary>Result of a placement check: the footprint's cell range, world centre and resting height.</summary>
public readonly record struct PlacementResult(PlacementReason Reason, int AnchorI, int AnchorJ, int SizeI, int SizeJ, Vector3 Centre)
{
    public bool Ok => Reason == PlacementReason.Ok;
}

/// <summary>Bodies that make a footprint "occupied" (mechs, squads, live enemies; not corpses).</summary>
public interface IOccupancy
{
    /// <summary>True if any body's circle overlaps the XZ rectangle [minX, maxX] × [minZ, maxZ].</summary>
    bool AnyBodyIn(float minX, float minZ, float maxX, float maxZ);
}

/// <summary>A placed structure on the grid (F3.3 placeholder; F3.4 attaches real emplacement state).</summary>
public sealed record PlacedStructure(int Id, int TypeIndex, int AnchorI, int AnchorJ, int SizeI, int SizeJ, int Rotation, Vector3 Centre, int Owner);

/// <summary>
/// The build grid (F3.3, GDD §6.2): the flow field's 2 m cells (same <see cref="FlowGrid"/>), a build-zone mask,
/// static cells from the cost field (props, the FOB), and per-cell occupancy by placed structures. Pure; the
/// placement checks are shared by the UI preview and the host's <c>BuildRequest</c> validation.
/// </summary>
public sealed class BuildGrid
{
    private readonly HeightField _hf;
    private readonly byte[] _static;
    private readonly List<PlacedStructure> _structures = new();
    private int _nextId = 1;

    public BuildGrid(FlowGrid grid, HeightField heightField, byte[] staticMask, IReadOnlyList<Rect2> zones, BuildRules rules)
    {
        Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        _hf = heightField ?? throw new ArgumentNullException(nameof(heightField));
        if (staticMask.Length != grid.CellCount) throw new ArgumentException("Static mask size mismatch.", nameof(staticMask));
        _static = staticMask;
        Rules = rules;
        Zones = zones;
        ZoneMask = new bool[grid.CellCount];
        Occupant = new int[grid.CellCount];
        for (int j = 0; j < grid.Depth; j++)
            for (int i = 0; i < grid.Width; i++)
            {
                var c = new Vector2(grid.CenterX(i), grid.CenterZ(j));
                foreach (var z in zones)
                    if (z.HasPoint(c)) { ZoneMask[grid.Index(i, j)] = true; break; }
            }
    }

    public FlowGrid Grid { get; }

    public BuildRules Rules { get; }

    public IReadOnlyList<Rect2> Zones { get; }

    /// <summary>True where the cell centre lies inside a build zone.</summary>
    public bool[] ZoneMask { get; }

    /// <summary>Structure id per cell (0 = free).</summary>
    public int[] Occupant { get; }

    public IReadOnlyList<PlacedStructure> Structures => _structures;

    /// <summary>Footprint size in cells after rotation (odd rotations swap X and Z).</summary>
    public static (int SizeI, int SizeJ) Rotated(int sizeX, int sizeZ, int rotation) =>
        (rotation & 1) == 0 ? (sizeX, sizeZ) : (sizeZ, sizeX);

    /// <summary>The anchor (min corner) cell that centres a footprint on <paramref name="point"/>.</summary>
    public (int AnchorI, int AnchorJ) AnchorFor(Vector3 point, int sizeI, int sizeJ)
    {
        float x0 = point.X - sizeI * Grid.CellSize * 0.5f, z0 = point.Z - sizeJ * Grid.CellSize * 0.5f;
        return ((int)MathF.Round((x0 - Grid.OriginX) * Grid.InvCellSize), (int)MathF.Round((z0 - Grid.OriginZ) * Grid.InvCellSize));
    }

    public PlacementResult Validate(int anchorI, int anchorJ, int sizeX, int sizeZ, int rotation, IOccupancy? bodies)
    {
        var (si, sj) = Rotated(sizeX, sizeZ, rotation);
        float cs = Grid.CellSize;
        float minX = Grid.OriginX + anchorI * cs, minZ = Grid.OriginZ + anchorJ * cs;
        float maxX = minX + si * cs, maxZ = minZ + sj * cs;
        var centre = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
        PlacementResult Fail(PlacementReason r) => new(r, anchorI, anchorJ, si, sj, centre with { Y = SafeHeight(centre) });

        if (anchorI < 0 || anchorJ < 0 || anchorI + si > Grid.Width || anchorJ + sj > Grid.Depth) return Fail(PlacementReason.OutOfBounds);
        for (int j = anchorJ; j < anchorJ + sj; j++)
            for (int i = anchorI; i < anchorI + si; i++)
                if (!ZoneMask[Grid.Index(i, j)]) return Fail(PlacementReason.OutsideZone);
        for (int j = anchorJ; j < anchorJ + sj; j++)
            for (int i = anchorI; i < anchorI + si; i++)
                if (_static[Grid.Index(i, j)] != CellKind.Free) return Fail(PlacementReason.Blocked);
        for (int j = anchorJ; j < anchorJ + sj; j++)
            for (int i = anchorI; i < anchorI + si; i++)
                if (Occupant[Grid.Index(i, j)] != 0) return Fail(PlacementReason.Overlap);
        for (int j = anchorJ; j < anchorJ + sj; j++)
            for (int i = anchorI; i < anchorI + si; i++)
                if (_hf.SlopeDegrees(Grid.CenterX(i), Grid.CenterZ(j)) > Rules.MaxSlopeDegrees) return Fail(PlacementReason.TooSteep);

        // Height spread over the cell corners; the structure rests at their average.
        float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
        int n = 0;
        for (int j = 0; j <= sj; j++)
            for (int i = 0; i <= si; i++)
            {
                float h = _hf.Sample(minX + i * cs, minZ + j * cs);
                lo = MathF.Min(lo, h);
                hi = MathF.Max(hi, h);
                sum += h;
                n++;
            }
        centre.Y = sum / n;
        if (hi - lo > Rules.MaxHeightSpread) return new(PlacementReason.Uneven, anchorI, anchorJ, si, sj, centre);
        if (bodies is not null && bodies.AnyBodyIn(minX, minZ, maxX, maxZ)) return new(PlacementReason.Occupied, anchorI, anchorJ, si, sj, centre);
        return new(PlacementReason.Ok, anchorI, anchorJ, si, sj, centre);
    }

    private float SafeHeight(Vector3 p) => _hf.Sample(p.X, p.Z);

    /// <summary>Occupies the footprint's cells (no checks: validate first). Returns the structure.</summary>
    public PlacedStructure Place(in PlacementResult r, int typeIndex, int rotation, int owner)
    {
        var s = new PlacedStructure(_nextId++, typeIndex, r.AnchorI, r.AnchorJ, r.SizeI, r.SizeJ, rotation, r.Centre, owner);
        for (int j = r.AnchorJ; j < r.AnchorJ + r.SizeJ; j++)
            for (int i = r.AnchorI; i < r.AnchorI + r.SizeI; i++)
                Occupant[Grid.Index(i, j)] = s.Id;
        _structures.Add(s);
        return s;
    }

    /// <summary>The structure covering world point (x, z), or null.</summary>
    public PlacedStructure? StructureAt(float x, float z)
    {
        if (x < Grid.OriginX || z < Grid.OriginZ || x >= Grid.MaxX || z >= Grid.MaxZ) return null;
        int id = Occupant[Grid.IndexOf(x, z)];
        if (id == 0) return null;
        foreach (var s in _structures) if (s.Id == id) return s;
        return null;
    }

    public bool Remove(int id)
    {
        int k = _structures.FindIndex(s => s.Id == id);
        if (k < 0) return false;
        var s = _structures[k];
        for (int j = s.AnchorJ; j < s.AnchorJ + s.SizeJ; j++)
            for (int i = s.AnchorI; i < s.AnchorI + s.SizeI; i++)
                if (Occupant[Grid.Index(i, j)] == id) Occupant[Grid.Index(i, j)] = 0;
        _structures.RemoveAt(k);
        return true;
    }
}
