namespace Bulwark.Sim.Swarm;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

public enum EnemyState : byte
{
    Advancing = 0,

    /// <summary>Arrived within the goal radius; stays put (F3.1 turns this into FOB attacks).</summary>
    AtGoal = 1,
}

public enum DespawnReason : byte
{
    Removed = 0,
    Killed = 1,
}

/// <summary>An enemy entered the sim (for replication, M6).</summary>
public readonly record struct EnemySpawned(ushort NetId, byte TypeId, Vector3 Position);

/// <summary>An enemy left the sim.</summary>
public readonly record struct EnemyDespawned(ushort NetId, DespawnReason Reason);

/// <summary>An enemy arrived at the goal (FOB). F3.1 turns this into FOB damage.</summary>
public readonly record struct EnemyReachedGoal(ushort NetId, byte TypeId);

/// <summary>
/// The swarm (F2.1, ARCHITECTURE §4): host-side struct-of-arrays enemy simulation with a fixed-capacity
/// pool, a spatial hash rebuilt every tick, 30 Hz movement and heightfield Y snapping. F2.1 movement is a
/// the flow field (F2.3) with hard cell collision (separation F2.4, combat F2.5). Never one node per enemy.
/// <para>
/// <see cref="NetId"/> is a rolling u16 (1..65535) that skips IDs still alive; it is also the FCS lock
/// target ID, so a recycled slot never inherits a lock. Allocation-free per tick.
/// </para>
/// </summary>
public sealed class EnemySim : ISimTickable, ILockTargetSource
{
    /// <summary>Clock order: after dummies (−500), before weapons (+50) and projectiles (+100).</summary>
    public const int TickOrder = -400;

    public const int DefaultCapacity = 4096;
    public const float DefaultCellSize = 4f;

    /// <summary>Push-out search radius, flow cells.</summary>
    public const int PushOutRings = 8;

    // ---- SoA (ARCHITECTURE §4.1) ----
    public readonly Vector3[] Position;
    public readonly Vector3[] PrevPosition;
    public readonly Vector3[] Velocity;
    public readonly float[] Heading;

    /// <summary>Heading at the previous tick (render interpolation).</summary>
    public readonly float[] PrevHeading;
    public readonly byte[] TypeId;
    public readonly float[] Hp;
    public readonly EnemyState[] State;
    public readonly float[] SpeedScale;
    public readonly float[] StateTimer;
    public readonly float[] AnimPhase;
    public readonly ushort[] NetId;

    private readonly int[] _active;
    private readonly int[] _activeIndex;
    private readonly int[] _free;
    private int _freeCount;
    private readonly int[] _slotByNetId = new int[65536];
    private ushort _nextNetId = 1;
    private uint _rng = 0x2545F491u;

    private readonly EnemyTypeTable _types;
    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private SpatialHash _hash;
    private int _hashWorldVersion = -1;

    public EnemySim(EnemyTypeTable types, SimWorld world, EventBus? events, int capacity = DefaultCapacity)
    {
        if (capacity <= 0 || capacity > 65535) throw new ArgumentOutOfRangeException(nameof(capacity));
        _types = types ?? throw new ArgumentNullException(nameof(types));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        Capacity = capacity;
        Position = new Vector3[capacity];
        PrevPosition = new Vector3[capacity];
        Velocity = new Vector3[capacity];
        Heading = new float[capacity];
        PrevHeading = new float[capacity];
        TypeId = new byte[capacity];
        Hp = new float[capacity];
        State = new EnemyState[capacity];
        SpeedScale = new float[capacity];
        StateTimer = new float[capacity];
        AnimPhase = new float[capacity];
        NetId = new ushort[capacity];
        _active = new int[capacity];
        _activeIndex = new int[capacity];
        _free = new int[capacity];
        Array.Fill(_slotByNetId, -1);
        _hash = new SpatialHash(-512f, -512f, 512f, 512f, DefaultCellSize, capacity);
        ResetSlots();
    }

    public int Capacity { get; }

    public EnemyTypeTable Types => _types;

    /// <summary>Live enemies.</summary>
    public int Count { get; private set; }

    public int AtGoalCount { get; private set; }

    public long TotalSpawned { get; private set; }

    /// <summary>Spawns rejected because the pool was full.</summary>
    public long Dropped { get; private set; }

    public double LastTickMs { get; private set; }

    public double LastHashMs { get; private set; }

    /// <summary>The spatial hash as of the start of the last tick.</summary>
    public SpatialHash Hash => _hash;

    public int ActiveSlot(int i) => _active[i];

    public bool IsAlive(int slot) => _activeIndex[slot] >= 0;

    /// <summary>Slot of a live enemy, or −1.</summary>
    public int SlotOf(ushort netId) => _slotByNetId[netId];

    // ---------------------------------------------------------------- spawn / despawn

    /// <returns>The new enemy's NetId, or 0 if the pool is full.</returns>
    public ushort Spawn(byte typeId, Vector3 position)
    {
        if (_freeCount == 0)
        {
            Dropped++;
            return 0;
        }
        ref readonly var type = ref _types[typeId];
        int slot = _free[--_freeCount];
        ushort id = NextFreeNetId();

        var hf = _world.HeightField;
        if (hf is not null) position.Y = hf.Sample(position.X, position.Z) + type.Height;
        Position[slot] = PrevPosition[slot] = position;
        Velocity[slot] = Vector3.Zero;
        Heading[slot] = PrevHeading[slot] = 0f;
        TypeId[slot] = typeId;
        Hp[slot] = type.MaxHp;
        State[slot] = EnemyState.Advancing;
        SpeedScale[slot] = 1f + (NextFloat() * 2f - 1f) * type.SpeedVariance;
        StateTimer[slot] = 0f;
        AnimPhase[slot] = NextFloat();
        NetId[slot] = id;
        _slotByNetId[id] = slot;
        _activeIndex[slot] = Count;
        _active[Count++] = slot;
        TotalSpawned++;
        _events?.Publish(new EnemySpawned(id, typeId, position));
        return id;
    }

    /// <summary>Spawns up to <paramref name="count"/> enemies scattered within <paramref name="scatter"/> m of <paramref name="center"/>.</summary>
    /// <returns>How many spawned.</returns>
    public int SpawnBurst(byte typeId, Vector3 center, int count, float scatter)
    {
        int spawned = 0;
        for (int i = 0; i < count; i++)
        {
            float a = NextFloat() * MathF.Tau, r = MathF.Sqrt(NextFloat()) * scatter;
            if (Spawn(typeId, center + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r)) == 0) break;
            spawned++;
        }
        return spawned;
    }

    public void Despawn(int slot, DespawnReason reason)
    {
        int index = _activeIndex[slot];
        if (index < 0) throw new InvalidOperationException($"Enemy slot {slot} is not alive.");
        if (State[slot] == EnemyState.AtGoal) AtGoalCount--;
        ushort id = NetId[slot];
        _slotByNetId[id] = -1;
        int last = _active[--Count];
        _active[index] = last;
        _activeIndex[last] = index;
        _activeIndex[slot] = -1;
        _free[_freeCount++] = slot;
        _events?.Publish(new EnemyDespawned(id, reason));
    }

    /// <summary>Removes every enemy (debug clear, level unload).</summary>
    public void Clear()
    {
        while (Count > 0) Despawn(_active[Count - 1], DespawnReason.Removed);
    }

    private void ResetSlots()
    {
        Count = 0;
        _freeCount = Capacity;
        for (int i = 0; i < Capacity; i++)
        {
            _free[i] = Capacity - 1 - i;
            _activeIndex[i] = -1;
        }
    }

    private ushort NextFreeNetId()
    {
        // Rolling counter; skip 0 and IDs still alive. At most Capacity IDs are live, so this terminates fast.
        while (true)
        {
            ushort id = _nextNetId;
            _nextNetId = (ushort)(_nextNetId == 65535 ? 1 : _nextNetId + 1);
            if (_slotByNetId[id] < 0) return id;
        }
    }

    // ---------------------------------------------------------------- tick

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        long start = Stopwatch.GetTimestamp();
        EnsureHash();
        _hash.Rebuild(Position, _active, Count);
        LastHashMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        var hf = _world.HeightField;
        var goal = _world.Goal;
        var flow = _world.Flow;
        float goalR2 = _world.GoalRadius * _world.GoalRadius;

        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            ref readonly var type = ref _types[TypeId[s]];
            var pos = Position[s];
            PrevPosition[s] = pos;
            PrevHeading[s] = Heading[s];
            var vel = Velocity[s];

            // Inside a solid cell (a blocker appeared on top of it; later: knockback): pop to the nearest free cell.
            if (flow is not null && flow.IsSolidAt(pos.X, pos.Z) && flow.TryNearestFree(pos.X, pos.Z, PushOutRings, out float fx, out float fz))
            {
                pos.X = fx;
                pos.Z = fz;
            }

            if (State[s] == EnemyState.Advancing && goal is { } g)
            {
                float dx = g.X - pos.X, dz = g.Z - pos.Z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= goalR2)
                {
                    State[s] = EnemyState.AtGoal;
                    vel = Vector3.Zero;
                    AtGoalCount++;
                    _events?.Publish(new EnemyReachedGoal(NetId[s], TypeId[s]));
                }
                else
                {
                    // Desired direction: the flow field (F2.3), else straight at the goal (no field yet,
                    // inside the goal area, or unreachable).
                    float inv = 1f / MathF.Sqrt(d2);
                    float dirX = dx * inv, dirZ = dz * inv;
                    if (flow is not null && flow.SampleDirection(pos.X, pos.Z, out float sx, out float sz)) { dirX = sx; dirZ = sz; }
                    float speed = type.MaxSpeed * SpeedScale[s];
                    float tx = dirX * speed, tz = dirZ * speed;
                    // Approach the desired velocity at Acceleration.
                    float ex = tx - vel.X, ez = tz - vel.Z;
                    float err = MathF.Sqrt(ex * ex + ez * ez);
                    float step = type.Acceleration * dt;
                    if (err <= step) { vel.X = tx; vel.Z = tz; }
                    else { vel.X += ex / err * step; vel.Z += ez / err * step; }
                }
            }
            else
            {
                vel = Vector3.Zero; // idle (no goal) or arrived
            }

            if (flow is null)
            {
                pos.X += vel.X * dt;
                pos.Z += vel.Z * dt;
            }
            else
            {
                // Hard cell collision, per axis, so enemies slide along walls instead of entering solids.
                float nx = pos.X + vel.X * dt;
                if (flow.IsSolidAt(nx, pos.Z)) vel.X = 0f;
                else pos.X = nx;
                float nz = pos.Z + vel.Z * dt;
                if (flow.IsSolidAt(pos.X, nz)) vel.Z = 0f;
                else pos.Z = nz;
            }
            pos.Y = hf is not null ? hf.Sample(pos.X, pos.Z) + type.Height : pos.Y;
            vel.Y = 0f;
            Position[s] = pos;
            Velocity[s] = vel;

            float hspeed2 = vel.X * vel.X + vel.Z * vel.Z;
            if (hspeed2 > 1e-4f) Heading[s] = MathF.Atan2(-vel.X, -vel.Z); // Godot yaw: 0 faces −Z
            // Walk cycles: distance / stride (renderer wraps with fract; float precision is fine for hours).
            AnimPhase[s] += MathF.Sqrt(hspeed2) * dt / (type.StrideLength > 0f ? type.StrideLength : 1.6f);
            StateTimer[s] += dt;
        }
        LastTickMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>(Re)builds the hash grid over the current map's bounds when the map changes.</summary>
    private void EnsureHash()
    {
        if (_hashWorldVersion == _world.Version) return;
        _hashWorldVersion = _world.Version;
        if (_world.HeightField is { } hf)
            _hash = new SpatialHash(hf.OriginX, hf.OriginZ, hf.MaxX, hf.MaxZ, DefaultCellSize, Capacity);
    }

    // ---------------------------------------------------------------- lock targets (F1.6)

    public void Get(int index, out LockCandidate candidate)
    {
        int s = _active[index];
        candidate = new LockCandidate
        {
            Id = NetId[s],
            Position = Position[s],
            Velocity = Velocity[s],
            Radius = _types[TypeId[s]].Radius,
        };
    }

    public bool TryGetById(int id, out LockCandidate candidate)
    {
        if (id is > 0 and <= 65535 && _slotByNetId[id] is var s and >= 0)
        {
            candidate = new LockCandidate { Id = id, Position = Position[s], Velocity = Velocity[s], Radius = _types[TypeId[s]].Radius };
            return true;
        }
        candidate = default;
        return false;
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
