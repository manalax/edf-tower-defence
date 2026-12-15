namespace Bulwark.Sim.Td;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

public readonly record struct EmplacementDeployed(int Id, Vector3 Centre);

public readonly record struct EmplacementDamaged(int Id, float Amount, Vector3 HitPoint, float HpAfter);

public readonly record struct EmplacementDestroyed(int Id, int TypeIndex, Vector3 Centre);

public readonly record struct EmplacementUpgraded(int Id, int Tier);

public readonly record struct EmplacementSold(int Id, int Refund);

/// <summary>Upgrade an emplacement one tier (F3.4). Host-validated: exists, deployed, below tier III, affordable.</summary>
public struct UpgradeRequest : ICommand
{
    public int StructureId;

    public readonly void Serialize(NetWriter writer) => writer.WriteInt(StructureId);

    public void Deserialize(ref NetReader reader) => StructureId = reader.ReadInt();
}

/// <summary>Sell an emplacement for a refund of total spent (F3.4, GDD §6.2).</summary>
public struct SellRequest : ICommand
{
    public int StructureId;

    public readonly void Serialize(NetWriter writer) => writer.WriteInt(StructureId);

    public void Deserialize(ref NetReader reader) => StructureId = reader.ReadInt();
}

/// <summary>One live emplacement (host state).</summary>
public sealed class Emplacement
{
    internal Emplacement(EmplacementSim sim, int id, int typeIndex, in EmplacementStats stats, PlacedStructure s, int[] cells)
    {
        Id = id;
        TypeIndex = typeIndex;
        Stats = stats;
        Owner = s.Owner;
        Centre = s.Centre;
        SizeI = s.SizeI;
        SizeJ = s.SizeJ;
        Cells = cells;
        Hp = stats.Tiers![0].Hp;
        TotalSpent = stats.Cost;
        DeployLeft = stats.DeploySeconds;
        Target = new EmplacementTarget(sim, this);
        if (stats.Kind == EmplacementKind.Turret) Brain = new TurretBrain((uint)(id * 2654435761u + 7u));
    }

    public int Id { get; }
    public int TypeIndex { get; }
    public EmplacementStats Stats { get; }
    public int Owner { get; }
    public Vector3 Centre { get; }
    public int SizeI { get; }
    public int SizeJ { get; }
    public int[] Cells { get; }

    /// <summary>0-based: 0 = tier I.</summary>
    public int Tier { get; internal set; }
    public float Hp { get; internal set; }
    public int TotalSpent { get; internal set; }
    public float DeployLeft { get; internal set; }
    public bool Deployed => DeployLeft <= 0f;
    public bool Alive { get; internal set; } = true;
    public TurretBrain? Brain { get; }
    public EmplacementTarget Target { get; }

    public ref readonly EmplacementTier TierStats => ref Stats.Tiers![Tier];

    public float MaxHp => TierStats.Hp;

    /// <summary>Points to reach the next tier, or −1 at tier III.</summary>
    public int NextUpgradeCost => Tier + 1 < Stats.TierCount ? Stats.Tiers![Tier + 1].UpgradeCost : -1;
}

/// <summary>An emplacement as an aggro target: a box footprint, a Structure for damage rules (F3.4).</summary>
public sealed class EmplacementTarget : IAggroTarget
{
    /// <summary>Skin around the footprint: enemies stand just outside the solid cells and still reach it.</summary>
    public const float Skin = 0.2f;

    private readonly EmplacementSim _sim;
    private readonly Emplacement _e;

    internal EmplacementTarget(EmplacementSim sim, Emplacement e)
    {
        _sim = sim;
        _e = e;
    }

    public int TargetId => EmplacementSim.TargetIdBase + _e.Id;
    public TargetKind Kind => _e.Stats.Kind == EmplacementKind.Barricade ? TargetKind.Blocker : TargetKind.Emplacement;
    public Vector3 FeetPosition => _e.Centre;
    public float BodyRadius => Skin;
    public float BodyHeight => _e.Stats.Height;
    public Vector3 Velocity => Vector3.Zero;
    public bool IsAlive => _e.Alive;
    public float KineticArmour => _e.TierStats.KineticArmour;
    public float EnergyArmour => _e.TierStats.EnergyArmour;
    public CombatantKind CombatKind => CombatantKind.Structure;
    public Vector2 FootprintHalfExtents => new(_e.SizeI * 0.5f * _sim.CellSize - Skin, _e.SizeJ * 0.5f * _sim.CellSize - Skin);

    public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) => _sim.Damage(_e, result.Damage, hitPoint);
}

/// <summary>
/// Emplacements (F3.4, GDD §6.2/§6.4): created from <see cref="StructurePlaced"/>, they deploy for
/// <c>DeploySeconds</c> (targetable, inactive), then turrets fight through a <see cref="TurretBrain"/> and every
/// footprint becomes a flow-field blocker at its <c>BreachCost</c> (F3.5: barricades ≈ 40 m, turrets 400 m, so routes
/// avoid turrets and only breach walls when it's cheaper than the detour).
/// Upgrades, sales (refund of total spent) and destruction free the grid cells through <see cref="BuildService"/>.
/// Kill credit: source id <see cref="SourceIdOf"/>, owned by the builder. Pure host service.
/// </summary>
public sealed class EmplacementSim : ISimTickable, IBlockerLookup
{
    public const int TickOrder = 60;

    /// <summary>Aggro target ids: base + structure id (players use peer ids, the FOB 1,000,001+).</summary>
    public const int TargetIdBase = 2_000_000;

    /// <summary>Flow-field blocker ids: base + structure id.</summary>
    public const int BlockerIdBase = 100_000;


    public const float RetargetInterval = 0.2f;
    public static readonly float TurnRate = Mathf.DegToRad(240f);

    private readonly Dictionary<int, Emplacement> _byId = new();
    private readonly List<Emplacement> _list = new();
    private readonly BuildService _build;
    private readonly SimWorld _world;
    private readonly EventBus? _events;

    public EmplacementSim(BuildService build, SimWorld world, EventBus? events)
    {
        _build = build ?? throw new ArgumentNullException(nameof(build));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        events?.Subscribe<StructurePlaced>(OnPlaced);
        events?.Subscribe<StructureRemoved>(OnRemoved);
    }

    public AggroTargets? Targets { get; set; }

    public FlowFieldService? Flow { get; set; }

    public EnemySim? Enemies { get; set; }

    public ProjectilePool? Pool { get; set; }

    public TeamPoints? Points { get; set; }

    /// <summary>True during the prep phase (F5.1): sells refund <c>PrepSellRefundFraction</c>.</summary>
    public bool PrepPhase { get; set; }

    public float CellSize => _build.Grid?.Grid.CellSize ?? 2f;

    public IReadOnlyList<Emplacement> All => _list;

    public int Count => _list.Count;

    public static int SourceIdOf(int id) => -(1000 + id);

    public Emplacement? Get(int id) => _byId.TryGetValue(id, out var e) ? e : null;

    /// <summary>Aggro target id of the landed emplacement occupying flow cell <paramref name="cellIndex"/>, or 0 (F3.5).</summary>
    public int TargetIdAt(int cellIndex)
    {
        var grid = _build.Grid;
        if (grid is null || (uint)cellIndex >= (uint)grid.Occupant.Length) return 0;
        int id = grid.Occupant[cellIndex];
        return id != 0 && _byId.TryGetValue(id, out var e) && e.Deployed ? e.Target.TargetId : 0;
    }

    private void OnPlaced(in StructurePlaced p)
    {
        var table = _build.Buildables;
        if (p.TypeIndex < 0 || p.TypeIndex >= table.Count || table[p.TypeIndex].TierCount == 0) return;
        var grid = _build.Grid;
        PlacedStructure? s = null;
        if (grid is not null) foreach (var x in grid.Structures) if (x.Id == p.Id) { s = x; break; }
        s ??= new PlacedStructure(p.Id, p.TypeIndex, p.AnchorI, p.AnchorJ, p.SizeI, p.SizeJ, p.Rotation, p.Centre, p.Owner);
        var cells = new int[p.SizeI * p.SizeJ];
        int k = 0;
        int width = grid?.Grid.Width ?? 0;
        for (int j = p.AnchorJ; j < p.AnchorJ + p.SizeJ; j++)
            for (int i = p.AnchorI; i < p.AnchorI + p.SizeI; i++)
                cells[k++] = j * width + i;
        var e = new Emplacement(this, p.Id, p.TypeIndex, table[p.TypeIndex], s, cells);
        _byId[e.Id] = e;
        _list.Add(e);
        Targets?.Add(e.Target);
        Points?.SetSourceOwner(SourceIdOf(e.Id), e.Owner);
        if (e.Deployed) Land(e);
    }

    private void OnRemoved(in StructureRemoved r)
    {
        if (!_byId.TryGetValue(r.Id, out var e)) return;
        Drop(e);
    }

    private void Drop(Emplacement e)
    {
        e.Alive = false;
        _byId.Remove(e.Id);
        _list.Remove(e);
        Targets?.Remove(e.Target);
        Flow?.RemoveBlocker(BlockerIdBase + e.Id);
    }

    public void SimTick(long tick, float dt)
    {
        for (int i = 0; i < _list.Count; i++)
        {
            var e = _list[i];
            if (!e.Deployed)
            {
                e.DeployLeft -= dt;
                if (e.Deployed) Land(e);
                continue;
            }
            if (e.Brain is { } brain && Enemies is { } enemies && Pool is { } pool)
            {
                ref readonly var t = ref e.TierStats;
                var p = new TurretParams
                {
                    Range = t.Range, FireInterval = t.FireInterval, Damage = t.Damage, ProjectileSpeed = t.ProjectileSpeed,
                    Spread = t.Spread, Impulse = t.Impulse, RetargetInterval = RetargetInterval, TurnRate = TurnRate,
                    OwnerId = SourceIdOf(e.Id),
                };
                var muzzle = e.Centre + new Vector3(0f, e.Stats.Height * 0.8f, 0f);
                brain.Step(dt, enemies, pool, p, muzzle, _world.Goal ?? muzzle);
            }
        }
    }

    private void Land(Emplacement e)
    {
        e.DeployLeft = 0f;
        if (Flow?.Cost is not null) Flow.SetBlocker(BlockerIdBase + e.Id, e.Cells, e.Stats.BreachCost);
        _events?.Publish(new EmplacementDeployed(e.Id, e.Centre));
    }

    internal void Damage(Emplacement e, float amount, Vector3 hitPoint)
    {
        if (!e.Alive || amount <= 0f) return;
        e.Hp = MathF.Max(0f, e.Hp - amount);
        _events?.Publish(new EmplacementDamaged(e.Id, amount, hitPoint, e.Hp));
        if (e.Hp > 0f) return;
        _events?.Publish(new EmplacementDestroyed(e.Id, e.TypeIndex, e.Centre));
        Drop(e);
        _build.RemoveStructure(e.Id);
    }

    /// <summary>Why an upgrade would be refused (Ok if it would succeed).</summary>
    public RejectReason CheckUpgrade(int id)
    {
        if (Get(id) is not { } e) return RejectReason.InvalidTarget;
        if (!e.Deployed || e.NextUpgradeCost < 0) return RejectReason.InvalidState;
        if (Points is { } p && !p.CanAfford(e.NextUpgradeCost)) return RejectReason.InsufficientPoints;
        return RejectReason.None;
    }

    public bool TryUpgrade(int id, int peer)
    {
        if (CheckUpgrade(id) != RejectReason.None) return false;
        var e = Get(id)!;
        int cost = e.NextUpgradeCost;
        if (Points is { } p && !p.TrySpend(cost, peer)) return false;
        float frac = e.MaxHp > 0f ? e.Hp / e.MaxHp : 1f;
        e.Tier++;
        e.Hp = e.MaxHp * frac;
        e.TotalSpent += cost;
        _events?.Publish(new EmplacementUpgraded(e.Id, e.Tier));
        return true;
    }

    /// <summary>Refund for selling now (floor of total spent × the current refund fraction).</summary>
    public int SellValue(Emplacement e)
    {
        var rules = Points?.Rules ?? EconomyRules.Default;
        float frac = PrepPhase ? rules.PrepSellRefundFraction : rules.SellRefundFraction;
        return (int)MathF.Floor(e.TotalSpent * frac);
    }

    public bool Sell(int id, int peer)
    {
        if (Get(id) is not { } e) return false;
        int refund = SellValue(e);
        Points?.Refund(refund, peer);
        _events?.Publish(new EmplacementSold(e.Id, refund));
        Drop(e);
        _build.RemoveStructure(e.Id);
        return true;
    }

    /// <summary>Mission restart: forget every emplacement (the grid is reset by <see cref="BuildService.Reset"/>).</summary>
    public void Reset()
    {
        while (_list.Count > 0) Drop(_list[^1]);
    }
}

public static class EmplacementCommands
{
    public static void Register(CommandDispatcher dispatcher, EmplacementSim sim)
    {
        dispatcher.AddValidator((in CommandContext _, in UpgradeRequest cmd) =>
            sim.CheckUpgrade(cmd.StructureId) is var r && r == RejectReason.None ? CommandResult.Ok : CommandResult.Reject(r));
        dispatcher.SetHandler((in CommandContext ctx, in UpgradeRequest cmd) => sim.TryUpgrade(cmd.StructureId, ctx.SenderPeer));
        dispatcher.AddValidator((in CommandContext _, in SellRequest cmd) =>
            sim.Get(cmd.StructureId) is null ? CommandResult.Reject(RejectReason.InvalidTarget) : CommandResult.Ok);
        dispatcher.SetHandler((in CommandContext ctx, in SellRequest cmd) => sim.Sell(cmd.StructureId, ctx.SenderPeer));
    }
}
