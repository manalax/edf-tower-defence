namespace Bulwark.Sim.Mission;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Squads;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Targets;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Godot;

/// <summary>Bonus objective kinds (F5.3, GDD §10.2).</summary>
public enum ObjectiveKind : byte
{
    /// <summary>Destroy Forward Hive: removes a spawn point.</summary>
    Hive = 0,

    /// <summary>Rescue Stranded Squad: escort it to the FOB; it joins the rescuer for free.</summary>
    Rescue = 1,

    /// <summary>Recover Data Cache: hold its zone for N seconds.</summary>
    Cache = 2,

    /// <summary>No-Leak: the FOB never takes enemy damage.</summary>
    NoLeak = 3,
}

public enum ObjectiveStatus : byte
{
    Active = 0,
    Complete = 1,
    Failed = 2,
}

/// <summary>Pure objective data (from <c>ObjectiveDef</c>).</summary>
public sealed class ObjectiveStats
{
    public ObjectiveKind Kind;
    public string DisplayName = "";
    public string Description = "";
    public string MarkerId = "";
    public int RewardPoints;
    public int RewardCredits;
    public string SecretUnlockId = "";

    public float HiveHp = 6000f;
    public float HiveRadius = 5f;
    public string SpawnPointId = "";
    public string GuardEnemyId = "enemy.skitter";
    public int GuardsStart = 10;
    public float GuardInterval = 20f;
    public int GuardBatch = 10;
    public int GuardCap = 50;
    public float GuardLeash = 25f;

    public string SquadId = "squad.rifle_team";
    public float RescueRadius = 15f;

    public float CacheRadius = 12f;
    public float CacheSeconds = 45f;
    public int AmbushSkitters = 30;
    public int AmbushSpitters = 6;
    public float AmbushMin = 35f;
    public float AmbushMax = 45f;

    public bool NeedsMarker => Kind != ObjectiveKind.NoLeak;
}

/// <summary>Runtime state of one objective.</summary>
public sealed class ObjectiveState
{
    internal ObjectiveState(int index, ObjectiveStats stats) { Index = index; Stats = stats; }

    public int Index { get; }
    public ObjectiveStats Stats { get; }
    public ObjectiveStatus Status { get; internal set; }

    /// <summary>Cache upload 0..1 (other kinds: 1 when complete).</summary>
    public float Progress { get; internal set; }
    public Vector3 Position { get; internal set; }
    public float Hp { get; internal set; }

    /// <summary>The peer credited with completing it (0 = team).</summary>
    public int Owner { get; internal set; }

    /// <summary>Rescue: the stranded squad's id (0 = none) and the peer it follows (0 = not reached yet).</summary>
    public int SquadId { get; internal set; }
    public int Rescuer { get; internal set; }

    public bool AmbushSpawned { get; internal set; }
    internal float GuardTimer;

    /// <summary>Guard tag in <see cref="EnemySim.GuardTag"/>.</summary>
    public byte GuardTag => (byte)(Index + 1);
}

public readonly record struct ObjectiveCompleted(int Index, ObjectiveKind Kind, int Owner);

public readonly record struct ObjectiveFailed(int Index, ObjectiveKind Kind);

/// <summary>
/// Bonus objectives (F5.3, GDD §10.2). Host-side; ticks between the wave spawner (870) and the mission (880) and only
/// while the mission is being played (<see cref="Running"/>, set by <see cref="MissionSim"/>). Forward Hives are lockable
/// targets and hostile structures the players' projectiles damage; destroying one removes its spawn point and releases
/// its guards to march. Rescue squads are free squads pinned until a mech reaches them, then follow that mech home.
/// Data caches upload while a mech stands in the zone and ambush the uploader once. No-Leak fails on any FOB damage.
/// </summary>
public sealed class ObjectiveSim : ISimTickable, ILockTargetSource, IHostileStructures
{
    public const int TickOrder = 875;

    /// <summary>Lock ids of hives: base + objective index.</summary>
    public const int TargetIdBase = 4_000_000;

    /// <summary>A rescued squad is home once its anchor is this far past the FOB's footprint, m.</summary>
    public const float RescueHomeMargin = 20f;

    private readonly EventBus? _events;
    private readonly List<ObjectiveState> _objectives = new();
    private readonly List<int> _hives = new(); // live hives (lock / structure iteration)
    private uint _rng = 0xA511E9B3u;

    public ObjectiveSim(EnemySim enemies, SimWorld world, EventBus? events)
    {
        Enemies = enemies;
        World = world;
        _events = events;
        events?.Subscribe<Bulwark.Sim.Td.FobDamaged>(OnFobDamaged);
    }

    public EnemySim Enemies { get; }
    public SimWorld World { get; }
    public SquadSim? Squads { get; set; }
    public TeamPoints? Points { get; set; }
    public FobSim? Fob { get; set; }
    public MechRegistry? Mechs { get; set; }

    /// <summary>Objectives tick only while the mission is being played (Prep / Wave / Intermission).</summary>
    public bool Running { get; set; }

    public IReadOnlyList<ObjectiveState> Objectives => _objectives;

    /// <summary>Creates the mission's objectives (on deploy): hives with their first guards, stranded squads.</summary>
    public void Load(IReadOnlyList<ObjectiveStats> stats)
    {
        Reset();
        for (int i = 0; i < stats.Count; i++)
        {
            var s = stats[i];
            var o = new ObjectiveState(i, s);
            if (s.NeedsMarker && World.ObjectiveMarkers.TryGetValue(s.MarkerId, out var p)) o.Position = p;
            _objectives.Add(o);
            switch (s.Kind)
            {
                case ObjectiveKind.Hive:
                    o.Hp = s.HiveHp;
                    _hives.Add(i);
                    SpawnGuards(o, s.GuardsStart);
                    break;
                case ObjectiveKind.Rescue:
                    int type = Squads is null ? -1 : Squads.Types.IndexOf(s.SquadId);
                    var sq = type >= 0 ? Squads!.SpawnStranded(type, o.Position) : null;
                    o.SquadId = sq?.Id ?? 0;
                    break;
            }
        }
    }

    /// <summary>Clears every objective and restores removed spawn points (mission restart / unload).</summary>
    public void Reset()
    {
        foreach (var o in _objectives)
            if (o.Stats.Kind == ObjectiveKind.Hive) Enemies.ReleaseGuards(o.GuardTag);
        _objectives.Clear();
        _hives.Clear();
        World.EnableAllSpawnPoints();
        Running = false;
    }

    /// <summary>The mission was won: No-Leak completes if the FOB was never hit.</summary>
    public void OnVictory()
    {
        foreach (var o in _objectives)
            if (o.Stats.Kind == ObjectiveKind.NoLeak && o.Status == ObjectiveStatus.Active) Complete(o, 0);
        Running = false;
    }

    public void SimTick(long tick, float dt)
    {
        if (!Running) return;
        foreach (var o in _objectives)
        {
            if (o.Status != ObjectiveStatus.Active) continue;
            switch (o.Stats.Kind)
            {
                case ObjectiveKind.Hive: StepHive(o, dt); break;
                case ObjectiveKind.Rescue: StepRescue(o); break;
                case ObjectiveKind.Cache: StepCache(o, dt); break;
            }
        }
    }

    // ---------------------------------------------------------------- hive

    private void StepHive(ObjectiveState o, float dt)
    {
        o.GuardTimer += dt;
        if (o.GuardTimer < o.Stats.GuardInterval) return;
        o.GuardTimer = 0f;
        int room = o.Stats.GuardCap - Enemies.CountGuards(o.GuardTag);
        SpawnGuards(o, Math.Min(o.Stats.GuardBatch, room));
    }

    private void SpawnGuards(ObjectiveState o, int count)
    {
        if (count <= 0 || !Enemies.Types.TryGetTypeId(o.Stats.GuardEnemyId, out byte type)) return;
        for (int k = 0; k < count; k++)
        {
            var p = Ring(o.Position, o.Stats.HiveRadius + 2f, o.Stats.HiveRadius + EnemySim.GuardPostRadius);
            if (Enemies.SpawnGuard(type, p, o.GuardTag, o.Position, o.Stats.GuardLeash) == 0) return;
        }
    }

    public int StructureCount => _hives.Count;

    public bool StructureAlive(int index) => _objectives[_hives[index]].Status == ObjectiveStatus.Active;

    public Vector3 StructureCentre(int index)
    {
        var o = _objectives[_hives[index]];
        return o.Position + new Vector3(0f, o.Stats.HiveRadius * 0.6f, 0f);
    }

    public float StructureRadius(int index) => _objectives[_hives[index]].Stats.HiveRadius;

    public int StructureOfTargetId(int targetId)
    {
        for (int k = 0; k < _hives.Count; k++)
            if (TargetIdBase + _hives[k] == targetId) return k;
        return -1;
    }

    /// <summary>Resolved damage to hive <paramref name="index"/> (structure index). Destroys it at 0 HP.</summary>
    public void DamageStructure(int index, float damage, int attackerId)
    {
        var o = _objectives[_hives[index]];
        if (o.Status != ObjectiveStatus.Active || damage <= 0f) return;
        o.Hp = MathF.Max(0f, o.Hp - damage);
        if (o.Hp > 0f) return;
        World.DisableSpawnPoint(o.Stats.SpawnPointId);
        Enemies.ReleaseGuards(o.GuardTag);
        Complete(o, attackerId > 0 ? attackerId : 0);
    }

    /// <summary>Damages the hive of objective <paramref name="objectiveIndex"/> directly (debug / tests).</summary>
    public void DamageHive(int objectiveIndex, float damage, int attackerId)
    {
        int k = _hives.IndexOf(objectiveIndex);
        if (k >= 0) DamageStructure(k, damage, attackerId);
    }

    // Lockable (FCS): live hives only.
    public int Count
    {
        get
        {
            int n = 0;
            foreach (int i in _hives) if (_objectives[i].Status == ObjectiveStatus.Active) n++;
            return n;
        }
    }

    public void Get(int index, out LockCandidate candidate)
    {
        int n = 0;
        foreach (int i in _hives)
        {
            var o = _objectives[i];
            if (o.Status != ObjectiveStatus.Active) continue;
            if (n++ == index)
            {
                candidate = Candidate(o);
                return;
            }
        }
        candidate = default;
    }

    public bool TryGetById(int id, out LockCandidate candidate)
    {
        int i = id - TargetIdBase;
        if (i >= 0 && i < _objectives.Count && _objectives[i].Stats.Kind == ObjectiveKind.Hive && _objectives[i].Status == ObjectiveStatus.Active)
        {
            candidate = Candidate(_objectives[i]);
            return true;
        }
        candidate = default;
        return false;
    }

    private static LockCandidate Candidate(ObjectiveState o) => new()
    {
        Id = TargetIdBase + o.Index,
        Position = o.Position + new Vector3(0f, o.Stats.HiveRadius * 0.6f, 0f),
        Velocity = Vector3.Zero,
        Radius = o.Stats.HiveRadius,
    };

    // ---------------------------------------------------------------- rescue

    private void StepRescue(ObjectiveState o)
    {
        var sq = Squads?.Get(o.SquadId);
        if (sq is null || sq.Alive == 0)
        {
            Fail(o);
            return;
        }
        if (o.Rescuer == 0)
        {
            if (NearestMech(sq.Anchor, o.Stats.RescueRadius, out int peer))
            {
                o.Rescuer = peer;
                Squads!.Order(sq.Id, SquadOrderKind.Follow, sq.Anchor, 0f, peer);
            }
            return;
        }
        if (Fob is { Active: true } fob)
        {
            float home = MathF.Max(fob.Stats.HalfExtents.X, fob.Stats.HalfExtents.Y) + RescueHomeMargin;
            var d = sq.Anchor - fob.Position;
            d.Y = 0f;
            if (d.LengthSquared() <= home * home)
            {
                Squads!.SetOwner(sq.Id, o.Rescuer);
                Squads.Order(sq.Id, SquadOrderKind.HoldArea, sq.Anchor, 0f, 0);
                Complete(o, o.Rescuer);
            }
        }
    }

    // ---------------------------------------------------------------- cache

    private void StepCache(ObjectiveState o, float dt)
    {
        if (!NearestMech(o.Position, o.Stats.CacheRadius, out int peer)) return;
        if (!o.AmbushSpawned)
        {
            o.AmbushSpawned = true;
            SpawnAmbush(o);
        }
        o.Progress = MathF.Min(1f, o.Progress + dt / MathF.Max(0.01f, o.Stats.CacheSeconds));
        if (o.Progress >= 1f) Complete(o, peer);
    }

    private void SpawnAmbush(ObjectiveState o)
    {
        void Spawn(string id, int count)
        {
            if (!Enemies.Types.TryGetTypeId(id, out byte type)) return;
            for (int k = 0; k < count; k++) Enemies.Spawn(type, Ring(o.Position, o.Stats.AmbushMin, o.Stats.AmbushMax));
        }
        Spawn("enemy.skitter", o.Stats.AmbushSkitters);
        Spawn("enemy.spitter", o.Stats.AmbushSpitters);
    }

    // ---------------------------------------------------------------- no-leak

    private void OnFobDamaged(in Bulwark.Sim.Td.FobDamaged e)
    {
        if (!Running) return;
        foreach (var o in _objectives)
            if (o.Stats.Kind == ObjectiveKind.NoLeak && o.Status == ObjectiveStatus.Active) Fail(o);
    }

    // ---------------------------------------------------------------- shared

    private bool NearestMech(Vector3 at, float radius, out int peer)
    {
        peer = 0;
        if (Mechs is null) return false;
        float best = radius * radius;
        bool found = false;
        foreach (var kv in Mechs.ByPeer)
        {
            if (kv.Value is IDownable { IsDowned: true }) continue;
            var d = kv.Value.WorldPosition - at;
            d.Y = 0f;
            float d2 = d.LengthSquared();
            if (d2 > best) continue;
            best = d2;
            peer = kv.Key;
            found = true;
        }
        return found;
    }

    private void Complete(ObjectiveState o, int owner)
    {
        o.Status = ObjectiveStatus.Complete;
        o.Progress = 1f;
        o.Owner = owner;
        if (o.Stats.RewardPoints > 0) Points?.Award(o.Stats.RewardPoints, PointsReason.Bonus, owner);
        _events?.Publish(new ObjectiveCompleted(o.Index, o.Stats.Kind, owner));
    }

    private void Fail(ObjectiveState o)
    {
        o.Status = ObjectiveStatus.Failed;
        _events?.Publish(new ObjectiveFailed(o.Index, o.Stats.Kind));
    }

    private Vector3 Ring(Vector3 centre, float min, float max)
    {
        float a = NextFloat() * MathF.Tau, r = min + NextFloat() * MathF.Max(0f, max - min);
        return centre + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
    }

    private float NextFloat()
    {
        uint x = _rng;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rng = x;
        return (x >> 8) * (1f / 16777216f);
    }
}
