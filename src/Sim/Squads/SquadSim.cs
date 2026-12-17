namespace Bulwark.Sim.Squads;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Godot;

/// <summary>A squad type (pure copy of <c>SquadDef</c>, F4.5).</summary>
public readonly record struct SquadStats
{
    public string Id { get; init; }
    public string DisplayName { get; init; }
    public int Cost { get; init; }
    public int Members { get; init; }
    public float MemberHp { get; init; }
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }
    public float Speed { get; init; }
    public float Radius { get; init; }
    public float Height { get; init; }
    public float Range { get; init; }
    public float FireInterval { get; init; }
    public float Damage { get; init; }
    public float ProjectileSpeed { get; init; }

    /// <summary>rad.</summary>
    public float Spread { get; init; }

    public float Impulse { get; init; }
    public float HoldRadius { get; init; }
    public float FormationSpacing { get; init; }
}

/// <summary>Squad types by a compact index (sorted ids).</summary>
public sealed class SquadTable
{
    private readonly SquadStats[] _items;

    public SquadTable(IEnumerable<SquadStats> items)
    {
        var list = new List<SquadStats>(items);
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        _items = list.ToArray();
    }

    public int Count => _items.Length;

    public ref readonly SquadStats this[int i] => ref _items[i];

    public int IndexOf(string id)
    {
        for (int i = 0; i < _items.Length; i++) if (_items[i].Id == id) return i;
        return -1;
    }
}

public enum SquadOrderKind : byte
{
    Move = 0,
    HoldArea = 1,
    Follow = 2,
    Guard = 3,
    Retreat = 4,
}

public readonly record struct SquadDeployed(int SquadId, int TypeIndex, int Owner, Vector3 Position);

public readonly record struct SquadMemberDied(int SquadId, int Member, Vector3 Position, Vector3 Velocity);

public readonly record struct SquadLost(int SquadId);

/// <summary>One live squad (host state).</summary>
public sealed class Squad
{
    internal Squad(int id, int typeIndex, int owner) { Id = id; TypeIndex = typeIndex; Owner = owner; }

    public int Id { get; }
    public int TypeIndex { get; }
    public int Owner { get; internal set; }

    /// <summary>Not bought (F5.3 rescued squad): outside <see cref="SquadSim.MaxSquads"/>. Owner 0 = nobody can order it.</summary>
    public bool Free { get; internal set; }
    public SquadOrderKind Order { get; internal set; } = SquadOrderKind.HoldArea;
    public Vector3 OrderPoint { get; internal set; }
    public float OrderRadius { get; internal set; }
    public int OrderTargetId { get; internal set; }

    /// <summary>Where the formation is centred (follows the path).</summary>
    public Vector3 Anchor { get; internal set; }

    /// <summary>Facing of the formation, rad.</summary>
    public float Heading { get; internal set; }

    public List<Vector3> Waypoints { get; } = new(64);
    public int WaypointIndex { get; internal set; }
    internal Vector3 PathGoal;
    internal float RepathTimer;
    internal int PathFlowGeneration = -1;
    public readonly List<int> Members = new(12);
    public int Alive { get; internal set; }

    public bool Arrived => WaypointIndex >= Waypoints.Count;
}

/// <summary>A squad member as an aggro target (kind Squad, NPC ally for damage rules).</summary>
public sealed class SquadMemberTarget : IAggroTarget
{
    private readonly SquadSim _sim;
    internal readonly int Index;

    internal SquadMemberTarget(SquadSim sim, int index) { _sim = sim; Index = index; }

    public int TargetId => SquadSim.MemberTargetIdBase + Index;
    public TargetKind Kind => TargetKind.Squad;
    public Vector3 FeetPosition => _sim.Position[Index];
    public float BodyRadius => _sim.StatsOf(Index).Radius;
    public float BodyHeight => _sim.StatsOf(Index).Height;
    public Vector3 Velocity => _sim.Velocity[Index];
    public bool IsAlive => _sim.Alive[Index];
    public float KineticArmour => _sim.StatsOf(Index).KineticArmour;
    public float EnergyArmour => _sim.StatsOf(Index).EnergyArmour;
    public CombatantKind CombatKind => CombatantKind.NpcAlly;

    public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) =>
        _sim.Damage(Index, result.Damage, result.Impulse, fromDir);
}

/// <summary>
/// NPC squads (F4.5, GDD §5.4/§7): bought with team points, deployed at the FOB, ordered by their owner. Members are
/// small arrays plus aggro-target wrappers (enemies fight them); the formation anchor follows an A* path on the 2 m
/// grid (props, the FOB and barricades are walls); members shoot player-pool rounds with attacker NpcAlly at enemies
/// in range (those attacking the squad first). Pure host service.
/// </summary>
public sealed class SquadSim : ISimTickable
{
    /// <summary>Right after the swarm (−400) and corpses (−350): enemies have moved; our shots fly this tick.</summary>
    public const int TickOrder = -340;

    public const int MemberTargetIdBase = 3_000_000;
    public const float RetargetInterval = 0.3f;
    public const float FollowDistance = 6f;
    public const float GuardRadius = 12f;
    public const float RepathInterval = 1f;

    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private readonly List<Squad> _squads = new();
    private readonly int[] _scratch = new int[512];
    private readonly Func<int, bool> _walkable;
    private GridPathfinder? _pathfinder;
    private FlowGrid? _pathGrid;
    private int _nextSquadId = 1;

    // Members (index = slot).
    public readonly Vector3[] Position, PrevPosition, Velocity;
    public readonly float[] Hp, Cooldown, Retarget, Heading;
    public readonly bool[] Alive;
    public readonly int[] SquadOf, Slot, TargetNetId;
    private readonly SquadMemberTarget[] _targets;
    private readonly int[] _typeOf;

    public SquadSim(SimWorld world, EventBus? events, SquadTable types, int maxSquads, int maxMembersPerSquad = 12)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        Types = types ?? throw new ArgumentNullException(nameof(types));
        MaxSquads = maxSquads;
        int cap = Math.Max(1, maxSquads) * maxMembersPerSquad;
        Position = new Vector3[cap];
        PrevPosition = new Vector3[cap];
        Velocity = new Vector3[cap];
        Hp = new float[cap];
        Cooldown = new float[cap];
        Retarget = new float[cap];
        Heading = new float[cap];
        Alive = new bool[cap];
        SquadOf = new int[cap];
        Slot = new int[cap];
        TargetNetId = new int[cap];
        _typeOf = new int[cap];
        _targets = new SquadMemberTarget[cap];
        for (int i = 0; i < cap; i++) _targets[i] = new SquadMemberTarget(this, i);
        _walkable = Walkable;
    }

    public SquadTable Types { get; }
    public int MaxSquads { get; }
    public int Capacity => Position.Length;
    public AggroTargets? Targets { get; set; }
    public EnemySim? Enemies { get; set; }
    public ProjectilePool? Pool { get; set; }
    public TeamPoints? Points { get; set; }
    public FlowFieldService? Flow { get; set; }
    public FobSim? Fob { get; set; }

    /// <summary>Mech positions by peer for Follow (set by the host glue).</summary>
    public Func<int, Vector3?>? MechPosition { get; set; }

    /// <summary>Centre of a Guard target (aggro target id → feet), from the aggro list by default.</summary>
    public IReadOnlyList<Squad> Squads => _squads;

    public int MembersAlive { get; private set; }

    public double LastPathMs { get; private set; }

    /// <summary>Sim time of the last step, ms.</summary>
    public double LastTickMs { get; private set; }

    public static int SourceIdOf(int squadId) => -(5000 + squadId);

    public ref readonly SquadStats StatsOf(int member) => ref Types[_typeOf[member]];

    public Squad? Get(int id)
    {
        foreach (var s in _squads) if (s.Id == id) return s;
        return null;
    }

    public SquadMemberTarget TargetOf(int member) => _targets[member];

    // ---------------------------------------------------------------- buying

    /// <summary>Why a buy would be refused (None = ok).</summary>
    public Bulwark.Net.Commands.RejectReason CheckBuy(int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= Types.Count) return Bulwark.Net.Commands.RejectReason.InvalidArgument;
        if (BoughtCount() >= MaxSquads) return Bulwark.Net.Commands.RejectReason.InvalidState;
        if (Fob is not { Active: true }) return Bulwark.Net.Commands.RejectReason.InvalidState;
        if (FreeSlots() < Types[typeIndex].Members) return Bulwark.Net.Commands.RejectReason.InvalidState;
        if (Points is { } p && !p.CanAfford(Types[typeIndex].Cost)) return Bulwark.Net.Commands.RejectReason.InsufficientPoints;
        return Bulwark.Net.Commands.RejectReason.None;
    }

    private int BoughtCount()
    {
        int n = 0;
        foreach (var sq in _squads) if (!sq.Free) n++;
        return n;
    }

    private int FreeSlots()
    {
        int n = 0;
        for (int i = 0; i < Capacity; i++) if (!Alive[i] && SquadOf[i] == 0) n++;
        return n;
    }

    public Squad? Buy(int typeIndex, int owner)
    {
        if (CheckBuy(typeIndex) != Bulwark.Net.Commands.RejectReason.None) return null;
        ref readonly var t = ref Types[typeIndex];
        if (Points is { } p && !p.TrySpend(t.Cost, owner)) return null;
        // Deploy on the FOB's rim facing the enemy spawns.
        var fob = Fob!;
        var toSpawn = _world.SpawnPoints.Length > 0 ? _world.SpawnPoints[0] - fob.Position : new Vector3(0, 0, -1);
        toSpawn.Y = 0f;
        var dir = toSpawn.LengthSquared() > 1e-4f ? toSpawn.Normalized() : Vector3.Forward;
        float rim = MathF.Max(fob.Stats.HalfExtents.X, fob.Stats.HalfExtents.Y) + 5f;
        return Deploy(typeIndex, owner, SnapWalkable(fob.Position + dir * rim), MathF.Atan2(-dir.X, -dir.Z), t.HoldRadius, free: false);
    }

    /// <summary>
    /// F5.3 Rescue Stranded Squad: a squad pinned at <paramref name="position"/>, owned by nobody (0), free of cost and
    /// outside the cap. Null if there aren't enough member slots.
    /// </summary>
    public Squad? SpawnStranded(int typeIndex, Vector3 position, float holdRadius = 4f)
    {
        if (typeIndex < 0 || typeIndex >= Types.Count || FreeSlots() < Types[typeIndex].Members) return null;
        return Deploy(typeIndex, 0, SnapWalkable(position), 0f, holdRadius, free: true);
    }

    /// <summary>Gives a squad to <paramref name="owner"/> (a rescued squad joining its rescuer).</summary>
    public void SetOwner(int squadId, int owner)
    {
        if (Get(squadId) is not { } sq) return;
        sq.Owner = owner;
        Points?.SetSourceOwner(SourceIdOf(sq.Id), owner);
    }

    private Squad Deploy(int typeIndex, int owner, Vector3 anchor, float heading, float holdRadius, bool free)
    {
        ref readonly var t = ref Types[typeIndex];
        var sq = new Squad(_nextSquadId++, typeIndex, owner) { Free = free };
        _squads.Add(sq);
        sq.Anchor = anchor;
        sq.Heading = heading;
        sq.Order = SquadOrderKind.HoldArea;
        sq.OrderPoint = anchor;
        sq.OrderRadius = holdRadius;
        int slot = 0;
        for (int i = 0; i < Capacity && slot < t.Members; i++)
        {
            if (Alive[i] || SquadOf[i] != 0) continue;
            Alive[i] = true;
            SquadOf[i] = sq.Id;
            Slot[i] = slot;
            _typeOf[i] = typeIndex;
            Hp[i] = t.MemberHp;
            Cooldown[i] = 0.1f * slot;
            Retarget[i] = 0f;
            TargetNetId[i] = 0;
            var p0 = FormationPoint(sq, slot, in t);
            Position[i] = PrevPosition[i] = p0 with { Y = Height(p0.X, p0.Z) };
            Velocity[i] = Vector3.Zero;
            Heading[i] = sq.Heading;
            sq.Members.Add(i);
            Targets?.Add(_targets[i]);
            slot++;
        }
        sq.Alive = sq.Members.Count;
        Points?.SetSourceOwner(SourceIdOf(sq.Id), owner);
        _events?.Publish(new SquadDeployed(sq.Id, typeIndex, owner, anchor));
        return sq;
    }

    // ---------------------------------------------------------------- orders

    /// <summary>Why an order would be refused for <paramref name="sender"/> (None = ok).</summary>
    public Bulwark.Net.Commands.RejectReason CheckOrder(int squadId, int sender, SquadOrderKind kind, int targetId)
    {
        var sq = Get(squadId);
        if (sq is null) return Bulwark.Net.Commands.RejectReason.InvalidTarget;
        if (sq.Owner != sender) return Bulwark.Net.Commands.RejectReason.NotOwner;
        if (kind is SquadOrderKind.Follow && (MechPosition?.Invoke(targetId) is null)) return Bulwark.Net.Commands.RejectReason.InvalidTarget;
        if (kind is SquadOrderKind.Guard && GuardCentre(targetId) is null) return Bulwark.Net.Commands.RejectReason.InvalidTarget;
        return Bulwark.Net.Commands.RejectReason.None;
    }

    public void Order(int squadId, SquadOrderKind kind, Vector3 point, float radius, int targetId)
    {
        var sq = Get(squadId);
        if (sq is null) return;
        ref readonly var t = ref Types[sq.TypeIndex];
        sq.Order = kind;
        sq.OrderPoint = point;
        sq.OrderRadius = radius > 0f ? radius : t.HoldRadius;
        sq.OrderTargetId = targetId;
        sq.RepathTimer = 0f;
        var goal = OrderGoal(sq);
        if (goal is { } g) PathTo(sq, g);
    }

    private Vector3? OrderGoal(Squad sq)
    {
        switch (sq.Order)
        {
            case SquadOrderKind.Move:
            case SquadOrderKind.HoldArea:
                return sq.OrderPoint;
            case SquadOrderKind.Follow:
                if (MechPosition?.Invoke(sq.OrderTargetId) is not { } m) return null;
                var away = sq.Anchor - m;
                away.Y = 0f;
                return away.LengthSquared() > FollowDistance * FollowDistance ? m + away.Normalized() * FollowDistance : (Vector3?)null;
            case SquadOrderKind.Guard:
                if (GuardCentre(sq.OrderTargetId) is not { } c) return null;
                var off = sq.Anchor - c;
                off.Y = 0f;
                var d = off.LengthSquared() > 1e-4f ? off.Normalized() : Vector3.Back;
                return c + d * GuardRadius * 0.6f;
            case SquadOrderKind.Retreat:
                if (Fob is not { Active: true } fob) return null;
                var toSquad = sq.Anchor - fob.Position;
                toSquad.Y = 0f;
                var dir = toSquad.LengthSquared() > 1e-4f ? toSquad.Normalized() : Vector3.Forward;
                return fob.Position + dir * (MathF.Max(fob.Stats.HalfExtents.X, fob.Stats.HalfExtents.Y) + 5f);
        }
        return null;
    }

    /// <summary>Feet of a guardable target (an emplacement or the FOB), by aggro target id.</summary>
    public Vector3? GuardCentre(int targetId)
    {
        var t = Targets?.ById(targetId);
        if (t is null || !t.IsAlive || t.Kind is not (TargetKind.Fob or TargetKind.Emplacement or TargetKind.Blocker)) return null;
        return t.FeetPosition;
    }

    private void PathTo(Squad sq, Vector3 goal)
    {
        sq.PathGoal = goal;
        sq.Waypoints.Clear();
        sq.WaypointIndex = 0;
        var pf = Pathfinder();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (pf is null || !pf.FindPath(sq.Anchor, goal, _walkable, sq.Waypoints)) sq.Waypoints.Add(goal);
        LastPathMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        sq.PathFlowGeneration = _world.Flow?.Generation ?? -1;
    }

    private GridPathfinder? Pathfinder()
    {
        var cost = Flow?.Cost;
        if (cost is null) return null;
        if (_pathfinder is null || !ReferenceEquals(_pathGrid, cost.Grid))
        {
            _pathGrid = cost.Grid;
            _pathfinder = new GridPathfinder(cost.Grid);
        }
        return _pathfinder;
    }

    private bool Walkable(int cell)
    {
        var cost = Flow?.Cost;
        if (cost is null) return true;
        if ((uint)cell >= (uint)cost.Static.Length || cost.Static[cell] != CellKind.Free) return false;
        var flow = _world.Flow;
        return flow is null || flow.Kind[cell] != CellKind.Blocker;
    }

    private bool WalkableAt(float x, float z)
    {
        var g = Flow?.Cost?.Grid;
        if (g is null) return true;
        if (x < g.OriginX || z < g.OriginZ || x >= g.MaxX || z >= g.MaxZ) return false;
        return Walkable(g.IndexOf(x, z));
    }

    private Vector3 SnapWalkable(Vector3 p)
    {
        var g = Flow?.Cost?.Grid;
        if (g is null || WalkableAt(p.X, p.Z)) return p with { Y = Height(p.X, p.Z) };
        for (int r = 1; r <= 8; r++)
            for (int k = 0; k < 16; k++)
            {
                float a = MathF.Tau * k / 16f;
                float x = p.X + MathF.Cos(a) * r * g.CellSize, z = p.Z + MathF.Sin(a) * r * g.CellSize;
                if (WalkableAt(x, z)) return new Vector3(x, Height(x, z), z);
            }
        return p;
    }

    private float Height(float x, float z) => _world.HeightField?.Sample(x, z) ?? 0f;

    /// <summary>True if the straight XZ line between two points stays on walkable cells.</summary>
    private bool Clear(Vector3 a, Vector3 b)
    {
        var pf = Pathfinder();
        var g = Flow?.Cost?.Grid;
        if (pf is null || g is null) return true;
        if (a.X < g.OriginX || a.Z < g.OriginZ || a.X >= g.MaxX || a.Z >= g.MaxZ) return false;
        if (b.X < g.OriginX || b.Z < g.OriginZ || b.X >= g.MaxX || b.Z >= g.MaxZ) return false;
        return pf.LineWalkable(g.IndexOf(a.X, a.Z), g.IndexOf(b.X, b.Z), _walkable);
    }

    private static Vector3 FormationPoint(Squad sq, int slot, in SquadStats t)
    {
        // 2 rows × 3 columns behind/around the anchor, rotated with the heading.
        int col = slot % 3, row = slot / 3;
        float x = (col - 1) * t.FormationSpacing, z = row * t.FormationSpacing;
        float c = MathF.Cos(sq.Heading), s = MathF.Sin(sq.Heading);
        // Heading 0 faces −Z: local +x is world +X, local +z (behind) is world +Z.
        return sq.Anchor + new Vector3(x * c + z * s, 0f, -x * s + z * c);
    }

    // ---------------------------------------------------------------- tick

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int alive = 0;
        for (int k = 0; k < _squads.Count; k++)
        {
            var sq = _squads[k];
            ref readonly var t = ref Types[sq.TypeIndex];
            StepOrder(sq, dt);
            AdvanceAnchor(sq, in t, dt);
            foreach (int m in sq.Members)
            {
                if (!Alive[m]) continue;
                alive++;
                PrevPosition[m] = Position[m];
                MoveMember(sq, m, in t, dt);
                Shoot(sq, m, in t, dt);
            }
        }
        MembersAlive = alive;
        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    private void StepOrder(Squad sq, float dt)
    {
        sq.RepathTimer -= dt;
        bool flowChanged = (_world.Flow?.Generation ?? -1) != sq.PathFlowGeneration;
        if (sq.Order is SquadOrderKind.Follow or SquadOrderKind.Guard)
        {
            if (sq.RepathTimer <= 0f)
            {
                sq.RepathTimer = RepathInterval;
                if (OrderGoal(sq) is { } g && (g.DistanceTo(sq.PathGoal) > 3f || flowChanged)) PathTo(sq, g);
                else if (sq.Order == SquadOrderKind.Guard && GuardCentre(sq.OrderTargetId) is null)
                    sq.Order = SquadOrderKind.HoldArea; // the guarded thing is gone: hold where we are
            }
        }
        else if (flowChanged && !sq.Arrived && sq.RepathTimer <= 0f)
        {
            sq.RepathTimer = RepathInterval;
            PathTo(sq, sq.PathGoal); // a wall went up or came down: route again
        }
        if (sq.Order == SquadOrderKind.Retreat && sq.Arrived)
        {
            sq.Order = SquadOrderKind.HoldArea;
            sq.OrderPoint = sq.Anchor;
        }
    }

    private void AdvanceAnchor(Squad sq, in SquadStats t, float dt)
    {
        if (sq.Arrived) return;
        float step = t.Speed * dt;
        var a = sq.Anchor;
        while (step > 0f && sq.WaypointIndex < sq.Waypoints.Count)
        {
            var w = sq.Waypoints[sq.WaypointIndex];
            var d = new Vector3(w.X - a.X, 0f, w.Z - a.Z);
            float len = d.Length();
            if (len <= step)
            {
                a = new Vector3(w.X, a.Y, w.Z);
                step -= len;
                sq.WaypointIndex++;
                continue;
            }
            var dir = d / len;
            a += dir * step;
            sq.Heading = MathF.Atan2(-dir.X, -dir.Z);
            step = 0f;
        }
        sq.Anchor = a with { Y = Height(a.X, a.Z) };
    }

    private void MoveMember(Squad sq, int m, in SquadStats t, float dt)
    {
        var p = Position[m];
        var want = FormationPoint(sq, Slot[m], in t);
        // A wall between the member and its slot: follow the anchor's trail instead (the anchor's path is walkable).
        if (!Clear(p, want))
        {
            want = sq.Anchor;
            if (!Clear(p, want) && sq.WaypointIndex > 0) want = sq.Waypoints[sq.WaypointIndex - 1] with { Y = p.Y };
        }
        var d = new Vector3(want.X - p.X, 0f, want.Z - p.Z);
        // Separation from squad-mates.
        foreach (int o in sq.Members)
        {
            if (o == m || !Alive[o]) continue;
            var q = Position[o];
            float dx = p.X - q.X, dz = p.Z - q.Z, d2 = dx * dx + dz * dz;
            float min = t.Radius * 2.5f;
            if (d2 < min * min && d2 > 1e-6f)
            {
                float dist = MathF.Sqrt(d2);
                d += new Vector3(dx, 0f, dz) / dist * (min - dist) * 2f;
            }
        }
        float len = d.Length();
        float speed = t.Speed * (len > 6f ? 1.25f : 1f); // stragglers catch up
        var v = len > 0.05f ? d / len * MathF.Min(speed, len / MathF.Max(dt, 1e-4f)) : Vector3.Zero;
        var np = p + v * dt;
        if (!WalkableAt(np.X, np.Z))
        {
            // Slide per axis along walls.
            if (WalkableAt(np.X, p.Z)) np.Z = p.Z;
            else if (WalkableAt(p.X, np.Z)) np.X = p.X;
            else np = p;
        }
        np.Y = Height(np.X, np.Z);
        Velocity[m] = (np - p) / MathF.Max(dt, 1e-4f);
        Position[m] = np;
        if (TargetNetId[m] == 0 && v.LengthSquared() > 0.01f) Heading[m] = MathF.Atan2(-v.X, -v.Z);
    }

    private void Shoot(Squad sq, int m, in SquadStats t, float dt)
    {
        var enemies = Enemies;
        var pool = Pool;
        Cooldown[m] = MathF.Max(0f, Cooldown[m] - dt);
        if (enemies is null || pool is null) return;
        var eye = Position[m] + new Vector3(0f, t.Height * 0.8f, 0f);
        int slot = TargetNetId[m] != 0 ? enemies.SlotOf((ushort)TargetNetId[m]) : -1;
        if (slot >= 0 && enemies.Position[slot].DistanceTo(eye) > t.Range) slot = -1;
        Retarget[m] -= dt;
        if (Retarget[m] <= 0f || slot < 0)
        {
            Retarget[m] = RetargetInterval;
            slot = PickTarget(sq, eye, t.Range);
            TargetNetId[m] = slot >= 0 ? enemies.NetId[slot] : 0;
        }
        if (slot < 0 || Cooldown[m] > 0f) return;
        var lead = Ballistics.InterceptPoint(eye, enemies.Position[slot], enemies.Velocity[slot], t.ProjectileSpeed);
        var dir = (lead - eye).Normalized();
        Heading[m] = MathF.Atan2(-dir.X, -dir.Z);
        dir = SpreadDir(dir, t.Spread, (uint)(m * 2654435761u) ^ (uint)(sq.Id * 40503) ^ _shots);
        _shots++;
        Cooldown[m] += t.FireInterval;
        pool.Spawn(new ProjectileSpawn
        {
            Position = eye + dir * 0.6f,
            Velocity = dir * t.ProjectileSpeed,
            Lifetime = t.Range * 1.4f / t.ProjectileSpeed,
            Damage = t.Damage,
            DamageType = (byte)Bulwark.Mech.DamageType.Kinetic,
            OwnerId = SourceIdOf(sq.Id),
            Attacker = CombatantKind.NpcAlly,
            Impulse = t.Impulse,
            VisualId = 0,
        });
        TotalShots++;
    }

    private uint _shots;

    public long TotalShots { get; private set; }

    /// <summary>Enemies attacking this squad first, then the nearest; a terrain line-of-sight check.</summary>
    private int PickTarget(Squad sq, Vector3 eye, float range)
    {
        var enemies = Enemies!;
        int n = enemies.EnemiesInRadius(eye, range, _scratch);
        int best = -1;
        float bestScore = float.MaxValue;
        var hf = _world.HeightField;
        for (int k = 0; k < n; k++)
        {
            int s = _scratch[k];
            if (!enemies.IsAlive(s)) continue;
            var p = enemies.Position[s];
            float dx = p.X - eye.X, dz = p.Z - eye.Z;
            float score = dx * dx + dz * dz;
            int tid = enemies.TargetId[s] - MemberTargetIdBase;
            if ((uint)tid < (uint)Capacity && SquadOf[tid] == sq.Id) score -= 1e7f;
            if (score >= bestScore) continue;
            if (hf is not null && hf.IntersectSegment(eye, p + new Vector3(0f, 0.5f, 0f), out float _)) continue;
            bestScore = score;
            best = s;
        }
        return best;
    }

    private static Vector3 SpreadDir(Vector3 dir, float cone, uint seed)
    {
        if (cone <= 0f) return dir;
        uint h = seed * 2246822519u + 0x9E3779B9u;
        h ^= h >> 15; h *= 2654435761u; h ^= h >> 13;
        float a = (h & 0xFFFF) / 65535f * MathF.Tau, r = MathF.Sqrt((h >> 16) / 65535f) * cone;
        var side = MathF.Abs(dir.Y) < 0.99f ? dir.Cross(Vector3.Up).Normalized() : Vector3.Right;
        var up = side.Cross(dir);
        return (dir + (side * MathF.Cos(a) + up * MathF.Sin(a)) * MathF.Tan(r)).Normalized();
    }

    // ---------------------------------------------------------------- damage

    internal void Damage(int m, float damage, float impulse, Vector3 fromDir)
    {
        if (!Alive[m] || damage <= 0f) return;
        Hp[m] -= damage;
        if (Hp[m] > 0f) return;
        Alive[m] = false;
        Targets?.Remove(_targets[m]);
        int squadId = SquadOf[m];
        var vel = Velocity[m] + fromDir * (2f + impulse);
        _events?.Publish(new SquadMemberDied(squadId, m, Position[m], vel));
        var sq = Get(squadId);
        if (sq is null) return;
        sq.Alive--;
        if (sq.Alive > 0) return;
        foreach (int o in sq.Members) SquadOf[o] = 0;
        _squads.Remove(sq);
        _events?.Publish(new SquadLost(squadId));
    }

    /// <summary>Mission restart: every squad gone.</summary>
    public void Reset()
    {
        for (int i = 0; i < Capacity; i++)
        {
            if (Alive[i]) Targets?.Remove(_targets[i]);
            Alive[i] = false;
            SquadOf[i] = 0;
        }
        _squads.Clear();
        MembersAlive = 0;
    }
}
