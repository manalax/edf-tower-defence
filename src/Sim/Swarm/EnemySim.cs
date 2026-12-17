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

    /// <summary>Diverted from the flow field toward an aggro target (F2.6).</summary>
    Engaging = 2,

    /// <summary>Within melee reach of its target, biting (F2.6).</summary>
    Attacking = 3,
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

/// <summary>An enemy died (F2.5). <paramref name="Velocity"/> includes the killing hit's impulse (corpse launch).</summary>
public readonly record struct EnemyKilled(ushort NetId, byte TypeId, Vector3 Position, Vector3 Velocity, float Heading, int KillerId);

/// <summary>Corpse piles under the swarm (F2.5): enemies ride up over them and slow down.</summary>
public interface IPileHeight
{
    /// <summary>Height of corpses above the terrain within <paramref name="radius"/> of (x, z), m (0 = none).</summary>
    float PileHeightAt(float x, float z, float radius);
}

/// <summary>An enemy arrived at the goal (FOB). F3.1 turns this into FOB damage.</summary>
public readonly record struct EnemyReachedGoal(ushort NetId, byte TypeId);

/// <summary>
/// The swarm (F2.1, ARCHITECTURE §4): host-side struct-of-arrays enemy simulation with a fixed-capacity
/// pool, a spatial hash rebuilt every tick, 30 Hz movement and heightfield Y snapping. F2.1 movement is a
/// the flow field (F2.3) with hard cell collision and neighbour separation (F2.4; combat F2.5). Never one node per enemy.
/// <para>
/// <see cref="NetId"/> is a rolling u16 (1..65535) that skips IDs still alive; it is also the FCS lock
/// target ID, so a recycled slot never inherits a lock. Allocation-free per tick.
/// </para>
/// </summary>
public sealed class EnemySim : ISimTickable, ILockTargetSource
{
    /// <summary>Clock order: after dummies (−500), before weapons (+50) and projectiles (+100).</summary>
    public const int TickOrder = -400;

    /// <summary>How far an enemy may have moved since the hash rebuild, m (queries widen cells by this).</summary>
    public const float HashMargin = 0.6f;

    public const int DefaultCapacity = 4096;
    public const float DefaultCellSize = 4f;

    /// <summary>Each enemy re-thinks its target every this many ticks (staggered by NetId), ARCHITECTURE §4.2.</summary>
    public const int DecisionSlices = 8;

    /// <summary>Extra distance before a ranged attacker stops firing and closes in again, m.</summary>
    public const float RangeHysteresis = 5f;

    /// <summary>Extra gap before an attacking enemy gives up the bite and closes in again, m.</summary>
    public const float ReachHysteresis = 0.3f;

    /// <summary>Hit flash duration, s.</summary>
    public const float HitFlashSeconds = 0.12f;

    /// <summary>Speed multiplier while crawling over a corpse pile.</summary>
    public const float CrawlSpeedFactor = 0.7f;

    /// <summary>Pile height above which an enemy counts as crawling, m.</summary>
    public const float CrawlThreshold = 0.2f;

    /// <summary>Push-out search radius, flow cells.</summary>
    public const int PushOutRings = 8;

    /// <summary>ARCHITECTURE §4.2: neighbours used for separation per enemy per tick.</summary>
    public const int MaxNeighbours = 8;

    /// <summary>F2.4: an enemy touching an arrived one within GoalRadius + this also arrives, m.</summary>
    public const float ContactArrivalMargin = 6f;

    /// <summary>Gap still counted as touching, m.</summary>
    public const float ContactSlack = 0.1f;

    /// <summary>Cap on the overlap correction per tick, m.</summary>
    public const float MaxPushPerTick = 0.5f;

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

    /// <summary>Seconds of hit flash left (renderer, F2.5).</summary>
    public readonly float[] HitFlash;

    /// <summary>Corpse-pile height under the enemy last tick, m (slows it down while crawling).</summary>
    public readonly float[] PileHeight;

    /// <summary>Aggro target id while Engaging/Attacking (0 = none, F2.6).</summary>
    public readonly int[] TargetId;

    /// <summary>1 while the current target is a blocker on this enemy's route (F3.5 AttackBlocker): no leash.</summary>
    public readonly byte[] OnBlocker;

    /// <summary>Seconds into the current bite cycle (Attacking).</summary>
    public readonly float[] AttackTimer;

    /// <summary>Bite clip progress 0..1 (≥ 1 = clip finished), for the renderer.</summary>
    public readonly float[] AttackPhase;

    /// <summary>Non-zero = a guard of objective <c>tag − 1</c> (F5.3): holds near <see cref="GuardHome"/> instead of
    /// following the route, and doesn't count toward wave clearing.</summary>
    public readonly byte[] GuardTag;
    public readonly Vector3[] GuardHome;

    /// <summary>A guard drops a target once it is this far from home, m.</summary>
    public readonly float[] GuardLeash;

    /// <summary>Guards mill within this distance of home, m.</summary>
    public const float GuardPostRadius = 8f;

    /// <summary>Live guards (any tag).</summary>
    public int GuardCount { get; private set; }

    /// <summary>Live enemies that count toward a wave (everything but guards).</summary>
    public int WaveCount => Count - GuardCount;

    private readonly int[] _active;
    private readonly int[] _activeIndex;
    private readonly int[] _free;
    private int _freeCount;
    private readonly int[] _slotByNetId = new int[65536];
    private ushort _nextNetId = 1;
    private uint _rng = 0x2545F491u;

    private readonly EnemyTypeTable _types;
    private readonly float _maxRadius;
    private readonly float[] _radius; // per-slot body radius (hot-loop copy of the type's)
    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private SpatialHash _hash;
    private int _hashWorldVersion = -1;

    public EnemySim(EnemyTypeTable types, SimWorld world, EventBus? events, int capacity = DefaultCapacity)
    {
        if (capacity <= 0 || capacity > 65535) throw new ArgumentOutOfRangeException(nameof(capacity));
        _types = types ?? throw new ArgumentNullException(nameof(types));
        for (int t = 0; t < types.Count; t++) _maxRadius = MathF.Max(_maxRadius, types[t].Radius);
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
        HitFlash = new float[capacity];
        _radius = new float[capacity];
        PileHeight = new float[capacity];
        TargetId = new int[capacity];
        OnBlocker = new byte[capacity];
        AttackTimer = new float[capacity];
        AttackPhase = new float[capacity];
        GuardTag = new byte[capacity];
        GuardHome = new Vector3[capacity];
        GuardLeash = new float[capacity];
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

    /// <summary>Targets enemies aggro on and bite (F2.6; set by the bootstrap). Mechs are also solid bodies.</summary>
    public Bulwark.Sim.Combat.AggroTargets? Targets { get; set; }

    /// <summary>Where ranged enemies' shots go (F2.7; set by the bootstrap).</summary>
    public Bulwark.Sim.Projectiles.IEnemyProjectileSpawner? ProjectileSpawner { get; set; }

    public long TotalShots { get; private set; }

    /// <summary>Damage rules for melee (F2.6).</summary>
    public Bulwark.Sim.Combat.CombatRules Rules { get; set; } = Bulwark.Sim.Combat.CombatRules.Default;

    /// <summary>Decision scans run last tick (time-sliced: ~1/<see cref="DecisionSlices"/> of enemies).</summary>
    public int LastDecisions { get; private set; }

    public int EngagedCount { get; private set; }

    public int AttackingCount { get; private set; }

    /// <summary>Enemies engaging or attacking a blocker on their route (F3.5).</summary>
    public int BlockerAttackers { get; private set; }

    /// <summary>Which landed emplacement blocks a flow cell (F3.5 AttackBlocker); null = blockers are just solid.</summary>
    public Bulwark.Sim.Combat.IBlockerLookup? Blockers { get; set; }

    public long TotalBites { get; private set; }

    /// <summary>Corpse piles to crawl over (F2.5; set by the bootstrap).</summary>
    public IPileHeight? Piles { get; set; }

    public long TotalKilled { get; private set; }

    /// <summary>F2.4 neighbour separation (benches/tests can turn it off for comparison).</summary>
    public bool SeparationEnabled { get; set; } = true;

    /// <summary>Neighbour candidates distance-tested last tick.</summary>
    public long LastNeighbourChecks { get; private set; }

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
        GuardTag[slot] = 0;
        Hp[slot] = type.MaxHp;
        State[slot] = EnemyState.Advancing;
        SpeedScale[slot] = 1f + (NextFloat() * 2f - 1f) * type.SpeedVariance;
        StateTimer[slot] = 0f;
        AnimPhase[slot] = NextFloat();
        HitFlash[slot] = 0f;
        PileHeight[slot] = 0f;
        _radius[slot] = type.Radius;
        TargetId[slot] = 0;
        OnBlocker[slot] = 0;
        AttackTimer[slot] = 0f;
        AttackPhase[slot] = 1f;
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

    /// <summary>Spawns a guard of an objective (F5.3) posted at <paramref name="home"/>. Returns its NetId or 0.</summary>
    public ushort SpawnGuard(byte typeId, Vector3 position, byte tag, Vector3 home, float leash)
    {
        if (tag == 0) throw new ArgumentOutOfRangeException(nameof(tag));
        ushort id = Spawn(typeId, position);
        if (id == 0) return 0;
        int slot = _slotByNetId[id];
        GuardTag[slot] = tag;
        GuardHome[slot] = home;
        GuardLeash[slot] = leash;
        GuardCount++;
        return id;
    }

    /// <summary>Live guards with <paramref name="tag"/>.</summary>
    public int CountGuards(byte tag)
    {
        int n = 0;
        for (int i = 0; i < Count; i++) if (GuardTag[_active[i]] == tag) n++;
        return n;
    }

    /// <summary>Guards of <paramref name="tag"/> lose their post and march like normal enemies.</summary>
    public void ReleaseGuards(byte tag)
    {
        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            if (GuardTag[s] != tag) continue;
            GuardTag[s] = 0;
            GuardCount--;
        }
    }

    public void Despawn(int slot, DespawnReason reason)
    {
        int index = _activeIndex[slot];
        if (index < 0) throw new InvalidOperationException($"Enemy slot {slot} is not alive.");
        if (State[slot] == EnemyState.AtGoal) AtGoalCount--;
        if (GuardTag[slot] != 0) GuardCount--;
        GuardTag[slot] = 0;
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
        GuardCount = 0;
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
        var piles = Piles;
        float goalR2 = _world.GoalRadius * _world.GoalRadius;

        // Snapshot pass: neighbour reads use tick-start positions (PrevPosition), so the result does not depend
        // on update order (F2.4). The hash above was built from the same positions.
        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            PrevPosition[s] = Position[s];
            PrevHeading[s] = Heading[s];
            if (HitFlash[s] > 0f) HitFlash[s] = MathF.Max(0f, HitFlash[s] - dt);
        }

        float contactR = _world.GoalRadius + ContactArrivalMargin;
        float contactR2 = contactR * contactR;
        bool separate = SeparationEnabled;
        long checks = 0;
        SnapshotTargets(Targets);
        bool hasTargets = _tCount > 0;
        long tick = _tick++;
        int decisions = 0, engaged = 0, attacking = 0, blockerAttackers = 0;

        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            ref readonly var type = ref _types[TypeId[s]];
            var pos = Position[s];
            var vel = Velocity[s];

            if (State[s] == EnemyState.AtGoal)
            {
                // Arrived: holds position as a fixed body for the others.
                Velocity[s] = Vector3.Zero;
                StateTimer[s] += dt;
                continue;
            }

            // Aggro (F2.6): leash every tick, re-pick targets on this enemy's decision slice.
            int target = -1;
            if (hasTargets)
            {
                if (TargetId[s] != 0)
                {
                    target = TargetIndexOf(TargetId[s]);
                    if (target < 0 || (OnBlocker[s] == 0 && Bulwark.Sim.Combat.AggroGeometry.CoreDistance(_tFeet[target], _tHalf[target], pos) > type.AggroRadius * type.LeashFactor)
                        || (GuardTag[s] != 0 && HorizontalDistance(pos, GuardHome[s]) > GuardLeash[s]))
                    {
                        target = -1;
                        Disengage(s);
                    }
                }
                if ((NetId[s] + tick) % DecisionSlices == 0)
                {
                    decisions++;
                    int picked = PickTarget(pos, in type);
                    if (picked >= 0 && picked != target)
                    {
                        target = picked;
                        TargetId[s] = _tId[picked];
                        OnBlocker[s] = 0;
                        if (State[s] != EnemyState.Attacking) State[s] = EnemyState.Engaging;
                    }
                    else if (target < 0 && flow is not null && Blockers is not null)
                    {
                        // F3.5 AttackBlocker: the route runs into a blocker (melee: just ahead; ranged: within range).
                        int blocker = ProbeBlocker(pos, in type, flow);
                        if (blocker >= 0)
                        {
                            target = blocker;
                            TargetId[s] = _tId[blocker];
                            OnBlocker[s] = 1;
                            State[s] = EnemyState.Engaging;
                        }
                    }
                }
            }
            else if (TargetId[s] != 0)
            {
                Disengage(s);
            }

            if (target < 0 && goal is not { })
            {
                // No goal and no target: idle, a fixed body.
                Velocity[s] = Vector3.Zero;
                StateTimer[s] += dt;
                continue;
            }

            // Inside a solid cell (a blocker appeared on top of it; later: knockback): pop to the nearest free cell.
            if (flow is not null && flow.IsSolidAt(pos.X, pos.Z) && flow.TryNearestFree(pos.X, pos.Z, PushOutRings, out float fx, out float fz))
            {
                pos.X = fx;
                pos.Z = fz;
            }

            // Neighbours (F2.4): separation steering, overlap correction, contact with arrived enemies.
            float sepX = 0f, sepZ = 0f, pushX = 0f, pushZ = 0f, nX = 0f, nZ = 0f;
            bool touchesArrived = false;
            if (separate) checks += Neighbours(s, in type, out sepX, out sepZ, out pushX, out pushZ, out nX, out nZ, out touchesArrived);
            // Aggro targets (mechs) are solid bodies for every moving enemy (F2.6).
            if (hasTargets) TargetBodies(pos, in type, ref pushX, ref pushZ, ref nX, ref nZ);

            float dirX, dirZ;
            float speedScale = 1f;
            if (target >= 0)
            {
                // Engaging / attacking: straight at the target (plus separation), bite when in reach.
                var tf = Bulwark.Sim.Combat.AggroGeometry.NearestCorePoint(_tFeet[target], _tHalf[target], pos);
                float tx0 = tf.X - pos.X, tz0 = tf.Z - pos.Z;
                float td = MathF.Sqrt(tx0 * tx0 + tz0 * tz0);
                bool ranged = type.AttackKind == AttackKind.Ranged;
                float reach = ranged ? type.FireRange : type.Radius + _tRadius[target] + type.MeleeReach;
                float hysteresis = ranged ? RangeHysteresis : ReachHysteresis;
                bool inReach = td <= reach + (State[s] == EnemyState.Attacking ? hysteresis : 0f);
                if (inReach)
                {
                    if (State[s] != EnemyState.Attacking)
                    {
                        State[s] = EnemyState.Attacking;
                        AttackTimer[s] = 0f;
                    }
                    if (ranged) Spit(s, in type, target, pos, tx0, tz0, td, dt);
                    else Bite(s, in type, _tRef[target], pos, tx0, tz0, td, dt);
                    dirX = dirZ = 0f; // stand and bite (separation still spreads the ring)
                    if (td > 1e-4f) Heading[s] = MathF.Atan2(-tx0, -tz0);
                    attacking++;
                }
                else
                {
                    if (State[s] == EnemyState.Attacking) { State[s] = EnemyState.Engaging; AttackPhase[s] = 1f; }
                    float inv0 = td > 1e-4f ? 1f / td : 0f;
                    dirX = tx0 * inv0;
                    dirZ = tz0 * inv0;
                }
                engaged++;
                if (OnBlocker[s] != 0) blockerAttackers++;
            }
            else if (GuardTag[s] != 0)
            {
                // Hive guard (F5.3): no route; drift back to its post and mill there.
                var h = GuardHome[s];
                float hx = h.X - pos.X, hz = h.Z - pos.Z;
                float hd = MathF.Sqrt(hx * hx + hz * hz);
                if (hd > GuardPostRadius) { dirX = hx / hd; dirZ = hz / hd; speedScale = 0.6f; }
                else { dirX = dirZ = 0f; }
            }
            else
            {
            var g = goal!.Value;
            float dx = g.X - pos.X, dz = g.Z - pos.Z;
            float d2 = dx * dx + dz * dz;
            if (!_hasFob && (d2 <= goalR2 || (touchesArrived && d2 <= contactR2)))
            {
                State[s] = EnemyState.AtGoal;
                Velocity[s] = Vector3.Zero;
                Position[s] = pos;
                AtGoalCount++;
                _events?.Publish(new EnemyReachedGoal(NetId[s], TypeId[s]));
                StateTimer[s] += dt;
                continue;
            }

            // Desired direction: the flow field (F2.3), else straight at the goal (no field yet, inside the goal
            // area, or unreachable); plus separation from neighbours, clamped to the enemy's speed.
            float inv = 1f / MathF.Sqrt(d2);
            dirX = dx * inv;
            dirZ = dz * inv;
            if (flow is not null && flow.SampleDirection(pos.X, pos.Z, out float sx, out float sz)) { dirX = sx; dirZ = sz; }
            }
            // Biting enemies drop separation steering so a ring can pack around the target (hard contacts still
            // apply); engaging ones near it use half, so they slide into gaps instead of being held off.
            float sepW = State[s] switch
            {
                EnemyState.Attacking when type.AttackKind == AttackKind.Melee => 0f, // pack the biting ring
                EnemyState.Attacking => type.SeparationWeight,                         // ranged: keep a spread firing line
                EnemyState.Engaging => type.SeparationWeight * 0.5f,
                _ => type.SeparationWeight,
            };
            dirX += sepX * sepW;
            dirZ += sepZ * sepW;
            float dl = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
            if (dl > 1f) { dirX /= dl; dirZ /= dl; }
            float speed = type.MaxSpeed * SpeedScale[s] * speedScale * (PileHeight[s] > CrawlThreshold ? CrawlSpeedFactor : 1f);
            float tx = dirX * speed, tz = dirZ * speed;
            // Approach the desired velocity at Acceleration.
            float ex = tx - vel.X, ez = tz - vel.Z;
            float err = MathF.Sqrt(ex * ex + ez * ez);
            float step = type.Acceleration * dt;
            if (err <= step) { vel.X = tx; vel.Z = tz; }
            else { vel.X += ex / err * step; vel.Z += ez / err * step; }

            // Contact constraint: don't drive into touching neighbours; slide along them instead (keeps crowds from
            // compressing and lets enemies flow around each other).
            float nl = MathF.Sqrt(nX * nX + nZ * nZ);
            if (nl > 1e-4f)
            {
                nX /= nl;
                nZ /= nl;
                float into = vel.X * nX + vel.Z * nZ;
                if (into < 0f) { vel.X -= into * nX; vel.Z -= into * nZ; }
            }

            // Overlap correction (positional, capped), then integrate. Both go through the solid-cell collision.
            float mx = vel.X * dt, mz = vel.Z * dt;
            if (separate)
            {
                float k = type.OverlapPush;
                float cx = pushX * k, cz = pushZ * k, cl = MathF.Sqrt(cx * cx + cz * cz);
                if (cl > MaxPushPerTick) { cx *= MaxPushPerTick / cl; cz *= MaxPushPerTick / cl; }
                mx += cx;
                mz += cz;
            }
            if (flow is null)
            {
                pos.X += mx;
                pos.Z += mz;
            }
            else
            {
                // Hard cell collision, per axis, so enemies slide along walls instead of entering solids.
                float nx = pos.X + mx;
                if (flow.IsSolidAt(nx, pos.Z)) vel.X = 0f;
                else pos.X = nx;
                float nz = pos.Z + mz;
                if (flow.IsSolidAt(pos.X, nz)) vel.Z = 0f;
                else pos.Z = nz;
            }
            // Hard constraint: never inside an aggro target's body (crowd pressure from behind can't push in).
            if (hasTargets) KeepOutOfTargets(ref pos, in type, flow);
            float pile = piles is not null ? piles.PileHeightAt(pos.X, pos.Z, type.Radius * 0.6f) : 0f;
            PileHeight[s] = pile;
            pos.Y = hf is not null ? hf.Sample(pos.X, pos.Z) + type.Height + pile : pos.Y;
            vel.Y = 0f;
            Position[s] = pos;
            Velocity[s] = vel;

            float hspeed2 = vel.X * vel.X + vel.Z * vel.Z;
            if (hspeed2 > 1e-4f && State[s] != EnemyState.Attacking) Heading[s] = MathF.Atan2(-vel.X, -vel.Z); // Godot yaw: 0 faces −Z
            // Walk cycles: distance / stride (renderer wraps with fract; float precision is fine for hours).
            AnimPhase[s] += MathF.Sqrt(hspeed2) * dt / (type.StrideLength > 0f ? type.StrideLength : 1.6f);
            StateTimer[s] += dt;
        }
        LastNeighbourChecks = checks;
        LastDecisions = decisions;
        EngagedCount = engaged;
        AttackingCount = attacking;
        BlockerAttackers = blockerAttackers;
        LastTickMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // ---------------------------------------------------------------- aggro & melee (F2.6)

    private long _tick;

    // Per-tick snapshot of aggro targets (F2.6): plain arrays, so the per-enemy loops make no interface/interop calls.
    private Bulwark.Sim.Combat.IAggroTarget[] _tRef = new Bulwark.Sim.Combat.IAggroTarget[8];
    private Vector3[] _tFeet = new Vector3[8];
    private float[] _tRadius = new float[8];
    private float[] _tHeight = new float[8];
    private Vector3[] _tVel = new Vector3[8];
    private int[] _tId = new int[8];
    private Bulwark.Sim.Combat.TargetKind[] _tKind = new Bulwark.Sim.Combat.TargetKind[8];
    private Vector2[] _tHalf = new Vector2[8];

    /// <summary>Per-target XZ bounds widened by the largest enemy radius + slack: a cheap reject before the exact
    /// contact maths (F4.5: squads add dozens of small targets).</summary>
    private float[] _tMinX = new float[8], _tMaxX = new float[8], _tMinZ = new float[8], _tMaxZ = new float[8];
    private int _tCount;

    /// <summary>A live FOB target exists this tick (F3.1): enemies attack it instead of stopping at the goal ring.</summary>
    private bool _hasFob;

    private void SnapshotTargets(Bulwark.Sim.Combat.AggroTargets? targets)
    {
        _tCount = 0;
        if (targets is null) return;
        int n = targets.Count;
        if (n > _tRef.Length)
        {
            int cap = Math.Max(n, _tRef.Length * 2); // rare: only when more targets register than ever before
            Array.Resize(ref _tRef, cap);
            Array.Resize(ref _tFeet, cap);
            Array.Resize(ref _tRadius, cap);
            Array.Resize(ref _tHeight, cap);
            Array.Resize(ref _tVel, cap);
            Array.Resize(ref _tId, cap);
            Array.Resize(ref _tKind, cap);
            Array.Resize(ref _tHalf, cap);
            Array.Resize(ref _tMinX, cap);
            Array.Resize(ref _tMaxX, cap);
            Array.Resize(ref _tMinZ, cap);
            Array.Resize(ref _tMaxZ, cap);
        }
        _hasFob = false;
        for (int i = 0; i < n; i++)
        {
            var t = targets[i];
            if (!t.IsAlive) continue;
            int k = _tCount++;
            _tRef[k] = t;
            _tFeet[k] = t.FeetPosition;
            _tRadius[k] = t.BodyRadius;
            _tHeight[k] = t.BodyHeight;
            _tVel[k] = t.Velocity;
            _tId[k] = t.TargetId;
            _tKind[k] = t.Kind;
            _tHalf[k] = t.FootprintHalfExtents;
            float reach = t.BodyRadius + _maxRadius + ContactSlack + 0.5f;
            _tMinX[k] = _tFeet[k].X - _tHalf[k].X - reach;
            _tMaxX[k] = _tFeet[k].X + _tHalf[k].X + reach;
            _tMinZ[k] = _tFeet[k].Z - _tHalf[k].Y - reach;
            _tMaxZ[k] = _tFeet[k].Z + _tHalf[k].Y + reach;
            _hasFob |= t.Kind == Bulwark.Sim.Combat.TargetKind.Fob;
        }
    }

    private int TargetIndexOf(int id)
    {
        for (int i = 0; i < _tCount; i++)
            if (_tId[i] == id) return i;
        return -1;
    }

    /// <summary>
    /// F3.5: the aggro-snapshot index of the blocker this enemy's route runs into, or −1. Melee types look one cell past
    /// their body along the flow direction; ranged types march the flow direction up to their fire range and take the
    /// first non-free cell.
    /// </summary>
    private int ProbeBlocker(Vector3 pos, in EnemyStats type, Bulwark.Sim.Flow.FlowFieldSnapshot flow)
    {
        if (!flow.SampleDirection(pos.X, pos.Z, out float dx, out float dz)) return -1;
        var g = flow.Grid;
        float cell = g.CellSize;
        bool ranged = type.AttackKind == AttackKind.Ranged;
        float maxD = ranged ? type.FireRange : type.Radius + cell * 0.75f;
        float d = ranged ? cell : maxD;
        for (; d <= maxD + 1e-3f; d += cell)
        {
            float x = pos.X + dx * d, z = pos.Z + dz * d;
            if (x < g.OriginX || z < g.OriginZ || x >= g.MaxX || z >= g.MaxZ) return -1;
            int c = g.IndexOf(x, z);
            byte kind = flow.Kind[c];
            if (kind == Bulwark.Sim.Flow.CellKind.Free) continue;
            if (kind != Bulwark.Sim.Flow.CellKind.Blocker) return -1;
            int id = Blockers!.TargetIdAt(c);
            return id != 0 ? TargetIndexOf(id) : -1;
        }
        return -1;
    }

    private void Disengage(int s)
    {
        TargetId[s] = 0;
        OnBlocker[s] = 0;
        AttackPhase[s] = 1f;
        AttackTimer[s] = 0f;
        if (State[s] is EnemyState.Engaging or EnemyState.Attacking) State[s] = EnemyState.Advancing;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Nearest live target of the first priority kind that has one within aggro range (distance to its footprint).</summary>
    private int PickTarget(Vector3 pos, in EnemyStats type)
    {
        var priority = type.TargetPriority;
        if (priority is null || type.AggroRadius <= 0f) return -1;
        float r2 = type.AggroRadius * type.AggroRadius;
        foreach (var kind in priority)
        {
            int best = -1;
            float bestD2 = r2;
            for (int i = 0; i < _tCount; i++)
            {
                if (_tKind[i] != kind) continue;
                float d = Bulwark.Sim.Combat.AggroGeometry.CoreDistance(_tFeet[i], _tHalf[i], pos);
                float d2 = d * d;
                if (d2 <= bestD2) { bestD2 = d2; best = i; }
            }
            if (best >= 0) return best;
        }
        return -1;
    }

    /// <summary>Bite cycle: the clip plays for AttackClipSeconds, the hit lands at MeleeWindup, repeats every MeleeInterval.</summary>
    private void Bite(int s, in EnemyStats type, Bulwark.Sim.Combat.IAggroTarget target, Vector3 pos, float tx, float tz, float td, float dt)
    {
        float before = AttackTimer[s];
        float now = before + dt;
        if (before < type.MeleeWindup && now >= type.MeleeWindup && type.MeleeDamage > 0f)
        {
            var e = new Bulwark.Sim.Combat.DamageEvent
            {
                Attacker = Bulwark.Sim.Combat.CombatantKind.Enemy,
                Victim = target.CombatKind,
                Damage = type.MeleeDamage,
                Type = type.MeleeDamageType,
                KineticArmour = target.KineticArmour,
                EnergyArmour = target.EnergyArmour,
                Impulse = type.MeleeImpulse,
            };
            var result = Bulwark.Sim.Combat.DamageResolver.Resolve(in e, Rules);
            float inv = td > 1e-4f ? 1f / td : 0f;
            var from = new Vector3(tx * inv, 0f, tz * inv);
            var hit = new Vector3(pos.X + from.X * type.Radius, pos.Y, pos.Z + from.Z * type.Radius);
            target.ApplyDamage(in result, hit, from, NetId[s]);
            TotalBites++;
        }
        if (now >= type.MeleeInterval) now -= type.MeleeInterval;
        AttackTimer[s] = now;
        AttackPhase[s] = type.AttackClipSeconds > 0f ? now / type.AttackClipSeconds : 1f;
    }

    /// <summary>Height above the target's feet that ranged enemies aim at, m (mech chest).</summary>
    public const float AimHeight = 1.8f;

    /// <summary>
    /// Ranged fire cycle (F2.7): the spit clip plays for AttackClipSeconds, the shot leaves at FireWindup, repeats every
    /// FireInterval. Aim leads the target (its current velocity over the flight time, two iterations), solves a low
    /// arc for the projectile speed and gravity, then adds a deterministic random spread.
    /// </summary>
    private void Spit(int s, in EnemyStats type, int target, Vector3 pos, float tx, float tz, float td, float dt)
    {
        float before = AttackTimer[s];
        float now = before + dt;
        if (before < type.FireWindup && now >= type.FireWindup && ProjectileSpawner is { } spawner)
        {
            float inv = td > 1e-4f ? 1f / td : 0f;
            var fwd = new Vector3(tx * inv, 0f, tz * inv);
            var muzzle = pos + fwd * (type.Radius * 0.9f) + new Vector3(0f, 0.45f, 0f);
            var aimBase = Bulwark.Sim.Combat.AggroGeometry.NearestCorePoint(_tFeet[target], _tHalf[target], pos) + new Vector3(0f, AimHeight, 0f);
            var tv = _tVel[target];
            tv.Y = 0f;
            var aim = aimBase;
            var launch = Bulwark.Sim.Projectiles.Ballistics.SolveArc(muzzle, aim, type.ProjectileSpeed, type.ProjectileGravity);
            for (int it = 0; it < 2; it++)
            {
                float t = Bulwark.Sim.Projectiles.Ballistics.FlightTime(muzzle, aim, launch);
                aim = aimBase + tv * t;
                launch = Bulwark.Sim.Projectiles.Ballistics.SolveArc(muzzle, aim, type.ProjectileSpeed, type.ProjectileGravity);
            }
            if (type.AimSpread > 0f)
            {
                // Deterministic per shot: hash of the shooter and its shot count.
                uint h = (uint)NetId[s] * 2654435761u ^ (uint)TotalShots * 40503u ^ 0x9E3779B9u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                float u = (h & 0xFFFF) / 65535f * 2f - 1f, v = (h >> 16) / 65535f * 2f - 1f;
                var yawed = launch.Rotated(Vector3.Up, u * type.AimSpread);
                var side = new Vector3(-yawed.Z, 0f, yawed.X);
                launch = side.LengthSquared() > 1e-6f ? yawed.Rotated(side.Normalized(), v * type.AimSpread) : yawed;
            }
            spawner.Launch(new Bulwark.Sim.Projectiles.EnemyProjectileSpawn
            {
                Position = muzzle,
                Velocity = launch,
                Gravity = type.ProjectileGravity,
                Lifetime = type.ProjectileLifetime,
                Damage = type.ProjectileDamage,
                DamageType = type.ProjectileDamageType,
                Splash = type.ProjectileSplash,
                Impulse = type.ProjectileImpulse,
                Visual = type.ProjectileVisual,
                Owner = NetId[s],
            });
            TotalShots++;
        }
        if (now >= type.FireInterval) now -= type.FireInterval;
        AttackTimer[s] = now;
        AttackPhase[s] = type.AttackClipSeconds > 0f ? now / type.AttackClipSeconds : 1f;
    }

    /// <summary>Aggro targets as fixed vertical cylinders: full overlap push + contact normal (enemies never overlap mechs).</summary>
    private void TargetBodies(Vector3 pos, in EnemyStats type, ref float pushX, ref float pushZ, ref float nX, ref float nZ)
    {
        for (int i = 0; i < _tCount; i++)
        {
            if (pos.X < _tMinX[i] || pos.X > _tMaxX[i] || pos.Z < _tMinZ[i] || pos.Z > _tMaxZ[i]) continue;
            var f = Bulwark.Sim.Combat.AggroGeometry.NearestCorePoint(_tFeet[i], _tHalf[i], pos);
            float contact = type.Radius + _tRadius[i];
            float dx = pos.X - f.X, dz = pos.Z - f.Z, d2 = dx * dx + dz * dz;
            float cs = contact + ContactSlack;
            if (d2 >= cs * cs) continue;
            if (pos.Y + type.Height * 0.5f < f.Y || pos.Y - type.Height > f.Y + _tHeight[i]) continue; // above / below it
            float d = MathF.Sqrt(d2);
            float ux = d > 1e-4f ? dx / d : 1f, uz = d > 1e-4f ? dz / d : 0f;
            float overlap = contact - d;
            if (overlap > 0f) { pushX += ux * overlap; pushZ += uz * overlap; }
            nX += ux;
            nZ += uz;
        }
    }

    private void KeepOutOfTargets(ref Vector3 pos, in EnemyStats type, Bulwark.Sim.Flow.FlowFieldSnapshot? flow)
    {
        for (int i = 0; i < _tCount; i++)
        {
            if (pos.X < _tMinX[i] || pos.X > _tMaxX[i] || pos.Z < _tMinZ[i] || pos.Z > _tMaxZ[i]) continue;
            var f = Bulwark.Sim.Combat.AggroGeometry.NearestCorePoint(_tFeet[i], _tHalf[i], pos);
            float contact = type.Radius + _tRadius[i];
            float dx = pos.X - f.X, dz = pos.Z - f.Z, d2 = dx * dx + dz * dz;
            if (d2 >= contact * contact) continue;
            if (pos.Y + type.Height * 0.5f < f.Y || pos.Y - type.Height > f.Y + _tHeight[i]) continue;
            float d = MathF.Sqrt(d2);
            float ux = d > 1e-4f ? dx / d : 1f, uz = d > 1e-4f ? dz / d : 0f;
            float nx = f.X + ux * contact, nz = f.Z + uz * contact;
            if (flow is null || !flow.IsSolidAt(nx, nz)) { pos.X = nx; pos.Z = nz; }
        }
    }

    /// <summary>
    /// Enemies whose body touches a vertical cylinder (feet, radius, height) — the mech's crowd query for
    /// <c>CrowdBlocking</c>. Uses the hash from the start of this tick (widened by <see cref="HashMargin"/>).
    /// </summary>
    public int CrowdContacts(Vector3 feet, float radius, float height, float slack, Span<int> results)
    {
        int n = 0;
        float pad = radius + _maxRadius + slack + HashMargin;
        int x0 = _hash.CellX(feet.X - pad), x1 = _hash.CellX(feet.X + pad);
        int z0 = _hash.CellZ(feet.Z - pad), z1 = _hash.CellZ(feet.Z + pad);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                foreach (int s in _hash.CellItems(cz * _hash.CellsX + cx))
                {
                    if (_activeIndex[s] < 0) continue;
                    ref readonly var type = ref _types[TypeId[s]];
                    var p = Position[s];
                    if (p.Y + type.Height * 0.5f < feet.Y || p.Y - type.Height > feet.Y + height) continue;
                    float r = radius + type.Radius + slack;
                    float dx = p.X - feet.X, dz = p.Z - feet.Z;
                    if (dx * dx + dz * dz > r * r) continue;
                    if (n == results.Length) return n;
                    results[n++] = s;
                }
        return n;
    }

    /// <summary>Moves an enemy by <paramref name="delta"/> (XZ) through the flow field's solid cells (mech shoves).</summary>
    public void Shove(int slot, Vector3 delta)
    {
        if (_activeIndex[slot] < 0) return;
        var p = Position[slot];
        var flow = _world.Flow;
        if (flow is null)
        {
            p.X += delta.X;
            p.Z += delta.Z;
        }
        else
        {
            if (!flow.IsSolidAt(p.X + delta.X, p.Z)) p.X += delta.X;
            if (!flow.IsSolidAt(p.X, p.Z + delta.Z)) p.Z += delta.Z;
        }
        var hf = _world.HeightField;
        if (hf is not null) p.Y = hf.Sample(p.X, p.Z) + _types[TypeId[slot]].Height + PileHeight[slot];
        Position[slot] = p;
    }

    // ---------------------------------------------------------------- combat (F2.5)

    /// <summary>
    /// Applies resolved damage (<see cref="Bulwark.Sim.Combat.DamageResolver"/> is the only source of the
    /// numbers). At 0 HP publishes <see cref="EnemyKilled"/> (velocity includes the impulse along
    /// <paramref name="hitDir"/>) and frees the slot.
    /// </summary>
    /// <returns>True if this hit killed the enemy.</returns>
    public bool ApplyDamage(int slot, float damage, float impulse, Vector3 hitDir, int attackerId)
    {
        if (_activeIndex[slot] < 0 || damage <= 0f && impulse <= 0f) return false;
        HitFlash[slot] = HitFlashSeconds;
        Hp[slot] -= damage;
        if (Hp[slot] > 0f) return false;
        TotalKilled++;
        var launch = Velocity[slot] + hitDir * impulse;
        _events?.Publish(new EnemyKilled(NetId[slot], TypeId[slot], Position[slot], launch, Heading[slot], attackerId));
        Despawn(slot, DespawnReason.Killed);
        return true;
    }

    /// <summary>
    /// Nearest enemy body (sphere of the type radius at its current centre) hit by the segment, using the
    /// spatial hash from the start of this tick (cells widened by <see cref="HashMargin"/> for movement since).
    /// Allocation-free.
    /// </summary>
    public bool RaycastEnemies(Vector3 from, Vector3 to, out int hitSlot, out float hitT)
    {
        hitSlot = -1;
        hitT = float.MaxValue;
        if (Count == 0) return false;
        float pad = HashMargin + _maxRadius;
        int x0 = _hash.CellX(MathF.Min(from.X, to.X) - pad), x1 = _hash.CellX(MathF.Max(from.X, to.X) + pad);
        int z0 = _hash.CellZ(MathF.Min(from.Z, to.Z) - pad), z1 = _hash.CellZ(MathF.Max(from.Z, to.Z) + pad);
        var seg = to - from;
        float a = seg.Dot(seg);
        if (a < 1e-12f) return false;
        for (int cz = z0; cz <= z1; cz++)
        {
            for (int cx = x0; cx <= x1; cx++)
            {
                var items = _hash.CellItems(cz * _hash.CellsX + cx);
                for (int n = 0; n < items.Length; n++)
                {
                    int s = items[n];
                    if (_activeIndex[s] < 0) continue;
                    float r = _types[TypeId[s]].Radius;
                    if (SegmentSphere(from, seg, a, Position[s], r, out float t) && t < hitT)
                    {
                        hitT = t;
                        hitSlot = s;
                    }
                }
            }
        }
        return hitSlot >= 0;
    }

    /// <summary>Live enemy slots whose centre is within <paramref name="radius"/> (3D) of <paramref name="center"/>.</summary>
    public int EnemiesInRadius(Vector3 center, float radius, Span<int> results)
    {
        int n = 0;
        float pad = radius + HashMargin;
        int x0 = _hash.CellX(center.X - pad), x1 = _hash.CellX(center.X + pad);
        int z0 = _hash.CellZ(center.Z - pad), z1 = _hash.CellZ(center.Z + pad);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                foreach (int s in _hash.CellItems(cz * _hash.CellsX + cx))
                {
                    if (_activeIndex[s] < 0) continue;
                    float rr = radius + _types[TypeId[s]].Radius;
                    if (Position[s].DistanceSquaredTo(center) > rr * rr) continue;
                    if (n == results.Length) return n;
                    results[n++] = s;
                }
        return n;
    }

    /// <summary>First t ∈ [0, 1] where from + t·seg enters the sphere (or 0 if it starts inside).</summary>
    public static bool SegmentSphere(Vector3 from, Vector3 seg, float segLen2, Vector3 center, float radius, out float t)
    {
        var m = from - center;
        float b = m.Dot(seg);
        float c = m.Dot(m) - radius * radius;
        t = 0f;
        if (c <= 0f) return true; // starts inside
        if (b > 0f) return false; // moving away
        float disc = b * b - segLen2 * c;
        if (disc < 0f) return false;
        t = (-b - MathF.Sqrt(disc)) / segLen2;
        return t <= 1f;
    }

    /// <summary>
    /// Scans the enemy's hash cell, then the 8 around it (tick-start positions). Separation steering uses at
    /// most <see cref="MaxNeighbours"/> within the separation radius (own cell first); contacts (overlap push,
    /// contact constraint, arrival) are resolved against every neighbour. Separation = Σ (1 − d/R)·away; push = Σ the
    /// overlap share (½ against movers, all of it against arrived enemies, which don't yield); contact = Σ unit
    /// normals away from touching neighbours (the velocity component into them is removed).
    /// </summary>
    /// <returns>Candidates distance-tested (stats).</returns>
    private int Neighbours(int s, in EnemyStats type, out float sepX, out float sepZ, out float pushX, out float pushZ,
        out float contactX, out float contactZ, out bool touchesArrived)
    {
        sepX = sepZ = pushX = pushZ = contactX = contactZ = 0f;
        touchesArrived = false;
        var p = PrevPosition[s];
        float R = type.SeparationRadius, R2 = R * R, invR = 1f / R;
        float farR = MathF.Max(R, type.Radius + _maxRadius + ContactSlack), farR2 = farR * farR;
        int cx = _hash.CellX(p.X), cz = _hash.CellZ(p.Z);
        int used = 0, tested = 0;
        for (int k = 0; k < 9; k++)
        {
            // Own cell first (k = 0), then the ring, so the nearest neighbours are the ones kept under the cap.
            int ox = k == 0 ? 0 : RingX[k - 1], oz = k == 0 ? 0 : RingZ[k - 1];
            int x = cx + ox, z = cz + oz;
            if ((uint)x >= (uint)_hash.CellsX || (uint)z >= (uint)_hash.CellsZ) continue;
            if (k > 0)
            {
                // Skip ring cells entirely out of range: beyond the separation radius once the steering cap is
                // full, and always beyond the contact range (largest possible contact).
                float cellX0 = _hash.MinX + x * _hash.CellSize, cellZ0 = _hash.MinZ + z * _hash.CellSize;
                float ddx = MathF.Max(0f, MathF.Max(cellX0 - p.X, p.X - (cellX0 + _hash.CellSize)));
                float ddz = MathF.Max(0f, MathF.Max(cellZ0 - p.Z, p.Z - (cellZ0 + _hash.CellSize)));
                float cellD2 = ddx * ddx + ddz * ddz;
                float reach = used < MaxNeighbours ? R : type.Radius + _maxRadius + ContactSlack;
                if (cellD2 >= reach * reach) continue;
            }
            _hash.CellRange(z * _hash.CellsX + x, out int start, out int end);
            var items = _hash.Items;
            var ix = _hash.ItemX;
            var iz = _hash.ItemZ;
            for (int n = start; n < end; n++)
            {
                // Hash positions = tick-start positions (= PrevPosition), streamed in cell order.
                float ax = p.X - ix[n], az = p.Z - iz[n], d2 = ax * ax + az * az;
                tested++;
                if (d2 >= farR2) continue; // beyond both the separation radius and any contact: the common case
                int o = items[n];
                if (o == s) continue;
                float contact = type.Radius + _radius[o];
                bool steer = d2 < R2 && used < MaxNeighbours;
                float cs = contact + ContactSlack;
                if (!steer && d2 >= cs * cs) continue; // contacts are always resolved; steering is capped
                if (steer) used++;
                float d = MathF.Sqrt(d2);
                if (d < 1e-4f)
                {
                    // Coincident: a stable direction from the pair's IDs.
                    float ang = ((NetId[s] * 2654435761u) ^ (NetId[o] * 40503u)) * (MathF.Tau / 4294967296f);
                    ax = MathF.Cos(ang);
                    az = MathF.Sin(ang);
                    d = 1e-4f;
                }
                else
                {
                    ax /= d;
                    az /= d;
                }
                if (steer)
                {
                    float w = 1f - d * invR;
                    sepX += ax * w;
                    sepZ += az * w;
                }
                bool arrived = State[o] == EnemyState.AtGoal;
                float overlap = contact - d;
                if (overlap > 0f)
                {
                    float share = arrived ? overlap : overlap * 0.5f;
                    pushX += ax * share;
                    pushZ += az * share;
                }
                if (overlap > -ContactSlack)
                {
                    contactX += ax;
                    contactZ += az;
                }
                if (arrived && d <= contact + ContactSlack) touchesArrived = true;
            }
        }
        return tested;
    }

    private static readonly int[] RingX = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] RingZ = { 0, 0, 1, -1, 1, -1, 1, -1 };

    /// <summary>
    /// Debug metric (F2.4 AC): among pairs of live enemies in contact (d &lt; rᵢ + rⱼ), the fraction overlapping
    /// by more than 25% of their combined radius (d &lt; 0.75 (rᵢ + rⱼ)). Uses the hash from the last tick;
    /// O(n · neighbours); call from tests/benches/overlay refresh, not per tick.
    /// </summary>
    public float OverlapFraction()
    {
        long touching = 0, deep = 0;
        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            var p = Position[s];
            float rs = _types[TypeId[s]].Radius;
            int cx = _hash.CellX(p.X), cz = _hash.CellZ(p.Z);
            for (int z = Math.Max(0, cz - 1); z <= Math.Min(_hash.CellsZ - 1, cz + 1); z++)
                for (int x = Math.Max(0, cx - 1); x <= Math.Min(_hash.CellsX - 1, cx + 1); x++)
                    foreach (int o in _hash.CellItems(z * _hash.CellsX + x))
                    {
                        if (o <= s || !IsAlive(o)) continue; // each pair once
                        var q = Position[o];
                        float c = rs + _types[TypeId[o]].Radius;
                        float d2 = (p.X - q.X) * (p.X - q.X) + (p.Z - q.Z) * (p.Z - q.Z);
                        if (d2 >= c * c) continue;
                        touching++;
                        if (d2 < 0.5625f * c * c) deep++;
                    }
        }
        return touching == 0 ? 0f : (float)deep / touching;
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
