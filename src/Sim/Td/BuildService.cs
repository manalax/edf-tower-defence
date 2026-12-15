namespace Bulwark.Sim.Td;

using System;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>Place a buildable on the grid (F3.3). Validated by the host: placement legality and points.</summary>
public struct BuildRequest : ICommand
{
    public ushort TypeIndex;
    public ushort AnchorI;
    public ushort AnchorJ;

    /// <summary>0..3 quarter turns.</summary>
    public byte Rotation;

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteUShort(TypeIndex);
        writer.WriteUShort(AnchorI);
        writer.WriteUShort(AnchorJ);
        writer.WriteByte(Rotation);
    }

    public void Deserialize(ref NetReader reader)
    {
        TypeIndex = reader.ReadUShort();
        AnchorI = reader.ReadUShort();
        AnchorJ = reader.ReadUShort();
        Rotation = reader.ReadByte();
    }
}

/// <summary>Debug-only (F3.3): removes the structure covering a world point, no refund (selling is F3.4).</summary>
public struct DebugRemoveStructureCommand : ICommand
{
    public float X;
    public float Z;

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteFloat(X);
        writer.WriteFloat(Z);
    }

    public void Deserialize(ref NetReader reader)
    {
        X = reader.ReadFloat();
        Z = reader.ReadFloat();
    }
}

public readonly record struct StructurePlaced(int Id, int TypeIndex, int AnchorI, int AnchorJ, int SizeI, int SizeJ, int Rotation, Vector3 Centre, int Owner);

public readonly record struct StructureRemoved(int Id, Vector3 Centre);

/// <summary>
/// Host build service (F3.3): owns the <see cref="BuildGrid"/> for the loaded map (rebuilt when the flow cost
/// field or build zones change), previews placements for the UI and validates/handles <see cref="BuildRequest"/>s.
/// Occupancy: Player-kind aggro targets (mechs, later squads) and live enemies; corpses don't block.
/// </summary>
public sealed class BuildService : IOccupancy
{
    private readonly SimWorld _world;
    private readonly FlowFieldService? _flow;
    private readonly EventBus? _events;
    private readonly int[] _near = new int[256];
    private CostField? _builtFor;
    private int _builtVersion = -1;

    public BuildService(SimWorld world, FlowFieldService? flow, EventBus? events, EmplacementTable buildables, BuildRules rules)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _flow = flow;
        _events = events;
        Buildables = buildables ?? throw new ArgumentNullException(nameof(buildables));
        Rules = rules;
    }

    public EmplacementTable Buildables { get; }

    public BuildRules Rules { get; }

    public TeamPoints? Points { get; set; }

    public EnemySim? Enemies { get; set; }

    public AggroTargets? Targets { get; set; }

    /// <summary>Explicit cost field (tests); otherwise the flow service's current one.</summary>
    public CostField? CostOverride { get; set; }

    /// <summary>The grid for the current map, or null when no map (or no cost field) is loaded.</summary>
    public BuildGrid? Grid
    {
        get
        {
            var cost = CostOverride ?? _flow?.Cost;
            var hf = _world.HeightField;
            if (cost is null || hf is null) { _grid = null; _builtFor = null; return null; }
            if (_grid is null || !ReferenceEquals(cost, _builtFor) || _world.BuildZonesVersion != _builtVersion)
            {
                _grid = new BuildGrid(cost.Grid, hf, cost.Static, _world.BuildZones, Rules);
                _builtFor = cost;
                _builtVersion = _world.BuildZonesVersion;
            }
            return _grid;
        }
    }

    private BuildGrid? _grid;

    /// <summary>Checks a placement as the host would (grid rules, bodies, points).</summary>
    public PlacementResult Validate(int typeIndex, int anchorI, int anchorJ, int rotation)
    {
        var grid = Grid;
        if (grid is null || typeIndex < 0 || typeIndex >= Buildables.Count) return new PlacementResult(PlacementReason.OutOfBounds, anchorI, anchorJ, 0, 0, Vector3.Zero);
        ref readonly var b = ref Buildables[typeIndex];
        var r = grid.Validate(anchorI, anchorJ, b.FootprintX, b.FootprintZ, rotation, this);
        if (r.Ok && Points is { } p && !p.CanAfford(b.Cost)) return r with { Reason = PlacementReason.NotEnoughPoints };
        return r;
    }

    /// <summary>UI preview: the footprint centred (snapped) on <paramref name="point"/>.</summary>
    public PlacementResult Preview(int typeIndex, Vector3 point, int rotation)
    {
        var grid = Grid;
        if (grid is null || typeIndex < 0 || typeIndex >= Buildables.Count) return new PlacementResult(PlacementReason.OutOfBounds, 0, 0, 0, 0, point);
        ref readonly var b = ref Buildables[typeIndex];
        var (si, sj) = BuildGrid.Rotated(b.FootprintX, b.FootprintZ, rotation);
        var (ai, aj) = grid.AnchorFor(point, si, sj);
        return Validate(typeIndex, ai, aj, rotation);
    }

    /// <summary>Places after a successful validation: spends the price, occupies the cells, publishes the event.</summary>
    public PlacedStructure? Build(int typeIndex, int anchorI, int anchorJ, int rotation, int owner)
    {
        var r = Validate(typeIndex, anchorI, anchorJ, rotation);
        if (!r.Ok) return null;
        ref readonly var b = ref Buildables[typeIndex];
        if (Points is { } p && !p.TrySpend(b.Cost, owner)) return null;
        var s = Grid!.Place(r, typeIndex, rotation, owner);
        _events?.Publish(new StructurePlaced(s.Id, s.TypeIndex, s.AnchorI, s.AnchorJ, s.SizeI, s.SizeJ, s.Rotation, s.Centre, s.Owner));
        return s;
    }

    public bool RemoveAt(float x, float z)
    {
        var grid = Grid;
        if (grid?.StructureAt(x, z) is not { } s) return false;
        return RemoveStructure(s.Id);
    }

    /// <summary>Frees a structure's cells and publishes <see cref="StructureRemoved"/> (sold, destroyed, debug).</summary>
    public bool RemoveStructure(int id)
    {
        var grid = Grid;
        if (grid is null) return false;
        PlacedStructure? found = null;
        foreach (var s in grid.Structures) if (s.Id == id) { found = s; break; }
        if (found is null || !grid.Remove(id)) return false;
        _events?.Publish(new StructureRemoved(found.Id, found.Centre));
        return true;
    }

    /// <summary>Drops every structure (mission restart).</summary>
    public void Reset()
    {
        var grid = _grid;
        if (grid is null) return;
        while (grid.Structures.Count > 0)
        {
            var s = grid.Structures[^1];
            grid.Remove(s.Id);
            _events?.Publish(new StructureRemoved(s.Id, s.Centre));
        }
    }

    public bool AnyBodyIn(float minX, float minZ, float maxX, float maxZ)
    {
        if (Targets is { } targets)
            for (int k = 0; k < targets.Count; k++)
            {
                var t = targets[k];
                if (!t.IsAlive || t.Kind is not (TargetKind.Player or TargetKind.Squad)) continue;
                if (CircleRect(t.FeetPosition.X, t.FeetPosition.Z, t.BodyRadius, minX, minZ, maxX, maxZ)) return true;
            }
        if (Enemies is { } enemies && enemies.Count > 0)
        {
            var c = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
            float reach = new Vector2(maxX - minX, maxZ - minZ).Length() * 0.5f + 2f;
            int n = enemies.EnemiesInRadius(c, reach, _near);
            for (int i = 0; i < n; i++)
            {
                int s = _near[i];
                if (!enemies.IsAlive(s)) continue;
                var p = enemies.Position[s];
                if (CircleRect(p.X, p.Z, enemies.Types[enemies.TypeId[s]].Radius, minX, minZ, maxX, maxZ)) return true;
            }
        }
        return false;
    }

    private static bool CircleRect(float x, float z, float r, float minX, float minZ, float maxX, float maxZ)
    {
        float dx = x - Math.Clamp(x, minX, maxX), dz = z - Math.Clamp(z, minZ, maxZ);
        return dx * dx + dz * dz < r * r;
    }
}

public static class BuildCommands
{
    public static void Register(CommandDispatcher dispatcher, BuildService build, bool debugBuild)
    {
        dispatcher.AddValidator((in CommandContext _, in BuildRequest cmd) =>
        {
            if (cmd.TypeIndex >= build.Buildables.Count || cmd.Rotation > 3) return CommandResult.Reject(RejectReason.InvalidArgument);
            var r = build.Validate(cmd.TypeIndex, cmd.AnchorI, cmd.AnchorJ, cmd.Rotation);
            return r.Reason switch
            {
                PlacementReason.Ok => CommandResult.Ok,
                PlacementReason.NotEnoughPoints => CommandResult.Reject(RejectReason.InsufficientPoints),
                _ => CommandResult.Reject(RejectReason.InvalidPlacement),
            };
        });
        dispatcher.SetHandler((in CommandContext ctx, in BuildRequest cmd) =>
            build.Build(cmd.TypeIndex, cmd.AnchorI, cmd.AnchorJ, cmd.Rotation, ctx.SenderPeer));

        dispatcher.AddValidator((in CommandContext _, in DebugRemoveStructureCommand cmd) =>
            debugBuild ? CommandResult.Ok : CommandResult.Reject(RejectReason.NotPermitted));
        dispatcher.SetHandler((in CommandContext _, in DebugRemoveStructureCommand cmd) => build.RemoveAt(cmd.X, cmd.Z));
    }
}
