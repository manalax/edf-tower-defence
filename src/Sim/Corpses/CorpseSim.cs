namespace Bulwark.Sim.Corpses;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>A corpse took enough damage to burst into gore (presentation spawns the VFX).</summary>
public readonly record struct CorpseGibbed(Vector3 Position, byte TypeId, Vector3 Velocity);

/// <summary>Something big that shoves corpses out of its way without being slowed (mechs).</summary>
public interface IBodyPusher
{
    /// <summary>Feet position.</summary>
    Vector3 PusherPosition { get; }

    Vector3 PusherVelocity { get; }

    /// <summary>Horizontal push radius, m.</summary>
    float PusherRadius { get; }

    /// <summary>Height of the pushing body above its feet, m.</summary>
    float PusherHeight { get; }
}

public enum CorpseState : byte
{
    Active = 0,

    /// <summary>Evicted by the FIFO cap: sinking into the ground, then freed.</summary>
    Sinking = 1,
}

/// <summary>
/// Physical corpses (F2.5, owner decision): struct-of-arrays bodies, never nodes or Godot physics bodies
/// (CLAUDE.md). Each is a heavy disc that falls, bounces once, slides with ground friction and rolls onto its
/// back. Newer corpses rest on older ones, so kills build piles. Walking enemies and mechs shove them, hits
/// knock them around and damage them, and past <c>CorpseHp</c> they gib (<see cref="CorpseGibbed"/>). A FIFO cap
/// (<see cref="MaxCorpses"/>) sinks the oldest. Movement respects the flow field's solid cells. Host-side,
/// deterministic and allocation-free per tick.
/// </summary>
public sealed class CorpseSim : ISimTickable, IPileHeight
{
    /// <summary>After EnemySim (−400): corpses spawned by this tick's kills settle next tick.</summary>
    public const int TickOrder = -350;

    public const int MaxCorpses = 500;
    public const int SinkingHeadroom = 32;
    public const float Gravity = 20f;
    public const float GroundFriction = 10f;
    public const float BounceSpeed = 3f;
    public const float Bounce = 0.25f;
    public const float SinkSeconds = 1f;

    /// <summary>Fraction of an overlapping walking enemy's velocity a corpse picks up per tick.</summary>
    public const float EnemyShove = 0.25f;

    /// <summary>Upward share of a hit impulse (a shot pops the body up a little).</summary>
    public const float HitLift = 0.35f;

    /// <summary>Most neighbours that push a corpse sideways per tick (cost bound).</summary>
    public const int MaxNeighbours = 8;

    /// <summary>
    /// Most nearby bodies checked for support (resting on top) per tick. Support must see the whole local pile:
    /// with only the first few bodies, which ones counted changed every tick and settled corpses popped up and down.
    /// </summary>
    public const int MaxSupportScan = 48;

    /// <summary>
    /// Lift onto a pile per tick is at most max(this × dt, one corpse thickness), so support changes never
    /// teleport a body several layers up.
    /// </summary>
    public const float MaxRiseSpeed = 6f;

    /// <summary>How fast a resting body sinks when its support drops by less than a layer (m/s).</summary>
    public const float MaxSettleSpeed = 1.5f;

    public readonly Vector3[] Position;
    public readonly Vector3[] PrevPosition;
    public readonly Vector3[] Velocity;
    public readonly float[] Yaw;
    public readonly float[] PrevYaw;
    public readonly float[] YawRate;

    /// <summary>Roll around the body axis, rad (π = on its back).</summary>
    public readonly float[] Roll;
    public readonly float[] PrevRoll;
    public readonly float[] RollRate;
    public readonly float[] Hp;
    public readonly byte[] TypeId;
    public readonly CorpseState[] State;
    public readonly float[] Timer;

    /// <summary>Spawn order (FIFO and pile layering: newer rests on older).</summary>
    public readonly long[] Seq;

    private readonly int[] _active;
    private readonly int[] _activeIndex;
    private readonly int[] _free;
    private int _freeCount;
    private readonly int[] _fifo;
    private readonly long[] _fifoSeq;
    private int _fifoHead, _fifoCount;
    private long _nextSeq = 1;

    private readonly EnemyTypeTable _types;
    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private SpatialHash _hash;
    private int _hashWorldVersion = -1;
    private float _maxRadius;

    public CorpseSim(EnemyTypeTable types, SimWorld world, EventBus? events)
    {
        _types = types ?? throw new ArgumentNullException(nameof(types));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        int cap = Capacity;
        Position = new Vector3[cap];
        PrevPosition = new Vector3[cap];
        Velocity = new Vector3[cap];
        Yaw = new float[cap];
        PrevYaw = new float[cap];
        YawRate = new float[cap];
        Roll = new float[cap];
        PrevRoll = new float[cap];
        RollRate = new float[cap];
        Hp = new float[cap];
        TypeId = new byte[cap];
        State = new CorpseState[cap];
        Timer = new float[cap];
        Seq = new long[cap];
        _active = new int[cap];
        _activeIndex = new int[cap];
        _free = new int[cap];
        _fifo = new int[cap * 2];
        _fifoSeq = new long[cap * 2];
        for (int i = 0; i < cap; i++)
        {
            _free[i] = cap - 1 - i;
            _activeIndex[i] = -1;
        }
        _freeCount = cap;
        for (int t = 0; t < types.Count; t++) _maxRadius = MathF.Max(_maxRadius, types[t].CorpseRadius);
        _hash = new SpatialHash(-512f, -512f, 512f, 512f, CellSize, cap);
        if (events is not null) events.Subscribe<EnemyKilled>(OnEnemyKilled);
    }

    public const float CellSize = 2f;

    public int Capacity => MaxCorpses + SinkingHeadroom;

    public int Count { get; private set; }

    /// <summary>Corpses not sinking (what the cap counts).</summary>
    public int ActiveCount { get; private set; }

    public long TotalSpawned { get; private set; }

    public long TotalGibbed { get; private set; }

    public double LastTickMs { get; private set; }

    /// <summary>Walking enemies shove corpses (set by the bootstrap).</summary>
    public EnemySim? Enemies { get; set; }

    /// <summary>Mechs and other big bodies that push corpses aside.</summary>
    public List<IBodyPusher> Pushers { get; } = new();

    public int ActiveSlot(int i) => _active[i];

    public bool IsAlive(int slot) => _activeIndex[slot] >= 0;

    public SpatialHash Hash => _hash;

    // ---------------------------------------------------------------- lifecycle

    private void OnEnemyKilled(in EnemyKilled e) => Spawn(e.TypeId, e.Position, e.Velocity, e.Heading);

    /// <returns>The slot, or −1 if even the sinking headroom is full (oldest sinking ones are freed first).</returns>
    public int Spawn(byte typeId, Vector3 position, Vector3 velocity, float yaw)
    {
        if (_freeCount == 0) ForceFreeOldestSinking();
        if (_freeCount == 0) return -1;
        ref readonly var type = ref _types[typeId];
        int slot = _free[--_freeCount];
        var hf = _world.HeightField;
        float ground = hf is not null ? hf.Sample(position.X, position.Z) + type.CorpseThickness * 0.5f : position.Y;
        position.Y = MathF.Max(position.Y, ground);
        Position[slot] = PrevPosition[slot] = position;
        Velocity[slot] = velocity;
        Yaw[slot] = PrevYaw[slot] = yaw;
        YawRate[slot] = 0f;
        Roll[slot] = PrevRoll[slot] = 0f;
        RollRate[slot] = 2.5f * MathF.PI; // flips onto its back in ~0.4 s
        Hp[slot] = type.CorpseHp;
        TypeId[slot] = typeId;
        State[slot] = CorpseState.Active;
        Timer[slot] = 0f;
        Seq[slot] = _nextSeq++;
        _activeIndex[slot] = Count;
        _active[Count++] = slot;
        ActiveCount++;
        TotalSpawned++;
        PushFifo(slot);
        EnforceCap();
        return slot;
    }

    public void Clear()
    {
        while (Count > 0) Free(_active[Count - 1]);
        _fifoHead = _fifoCount = 0;
    }

    private void Free(int slot)
    {
        int index = _activeIndex[slot];
        if (index < 0) return;
        if (State[slot] == CorpseState.Active) ActiveCount--;
        int last = _active[--Count];
        _active[index] = last;
        _activeIndex[last] = index;
        _activeIndex[slot] = -1;
        _free[_freeCount++] = slot;
    }

    private void PushFifo(int slot)
    {
        if (_fifoCount == _fifo.Length) CompactFifo();
        int at = (_fifoHead + _fifoCount) % _fifo.Length;
        _fifo[at] = slot;
        _fifoSeq[at] = Seq[slot];
        _fifoCount++;
    }

    private void CompactFifo()
    {
        // Drop stale entries (gibbed or freed corpses) in place.
        int n = 0;
        for (int k = 0; k < _fifoCount; k++)
        {
            int at = (_fifoHead + k) % _fifo.Length;
            int s = _fifo[at];
            if (_activeIndex[s] < 0 || Seq[s] != _fifoSeq[at]) continue;
            int to = (_fifoHead + n) % _fifo.Length;
            _fifo[to] = s;
            _fifoSeq[to] = _fifoSeq[at];
            n++;
        }
        _fifoCount = n;
    }

    /// <summary>FIFO: while over the cap, the oldest active corpse starts sinking.</summary>
    private void EnforceCap()
    {
        while (ActiveCount > MaxCorpses && _fifoCount > 0)
        {
            int s = _fifo[_fifoHead];
            long seq = _fifoSeq[_fifoHead];
            _fifoHead = (_fifoHead + 1) % _fifo.Length;
            _fifoCount--;
            if (_activeIndex[s] < 0 || Seq[s] != seq || State[s] != CorpseState.Active) continue;
            State[s] = CorpseState.Sinking;
            Timer[s] = 0f;
            ActiveCount--;
        }
    }

    private void ForceFreeOldestSinking()
    {
        int best = -1;
        long bestSeq = long.MaxValue;
        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            if (State[s] == CorpseState.Sinking && Seq[s] < bestSeq) { bestSeq = Seq[s]; best = s; }
        }
        if (best >= 0) Free(best);
    }

    // ---------------------------------------------------------------- damage

    /// <summary>
    /// Applies resolved damage and knockback (impulse m/s for a unit mass, along <paramref name="dir"/>, with a
    /// little lift and spin). At 0 HP publishes <see cref="CorpseGibbed"/> and frees the slot.
    /// </summary>
    /// <returns>True if the corpse gibbed.</returns>
    public bool ApplyDamage(int slot, float damage, float impulse, Vector3 dir)
    {
        if (_activeIndex[slot] < 0 || State[slot] == CorpseState.Sinking) return false;
        ref readonly var type = ref _types[TypeId[slot]];
        float dv = impulse / type.CorpseMass;
        var v = Velocity[slot];
        v.X += dir.X * dv;
        v.Z += dir.Z * dv;
        v.Y += MathF.Max(0f, dir.Y) * dv + HitLift * dv;
        Velocity[slot] = v;
        // Spin from the hit, sign from the stable spawn order (deterministic).
        YawRate[slot] += ((Seq[slot] & 1) == 0 ? 1f : -1f) * dv * 1.5f;
        RollRate[slot] += dv * 0.8f;
        Hp[slot] -= damage;
        if (Hp[slot] > 0f) return false;
        TotalGibbed++;
        _events?.Publish(new CorpseGibbed(Position[slot], TypeId[slot], v));
        Free(slot);
        return true;
    }

    // ---------------------------------------------------------------- queries

    public bool RaycastCorpses(Vector3 from, Vector3 to, out int hitSlot, out float hitT)
    {
        hitSlot = -1;
        hitT = float.MaxValue;
        if (Count == 0) return false;
        var seg = to - from;
        float a = seg.Dot(seg);
        if (a < 1e-12f) return false;
        float pad = _maxRadius + 1f;
        int x0 = _hash.CellX(MathF.Min(from.X, to.X) - pad), x1 = _hash.CellX(MathF.Max(from.X, to.X) + pad);
        int z0 = _hash.CellZ(MathF.Min(from.Z, to.Z) - pad), z1 = _hash.CellZ(MathF.Max(from.Z, to.Z) + pad);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                foreach (int s in _hash.CellItems(cz * _hash.CellsX + cx))
                {
                    if (_activeIndex[s] < 0 || State[s] != CorpseState.Active) continue;
                    if (EnemySim.SegmentSphere(from, seg, a, Position[s], _types[TypeId[s]].CorpseRadius, out float t) && t < hitT)
                    {
                        hitT = t;
                        hitSlot = s;
                    }
                }
        return hitSlot >= 0;
    }

    public int CorpsesInRadius(Vector3 center, float radius, Span<int> results)
    {
        int n = 0;
        float pad = radius + _maxRadius + 1f;
        int x0 = _hash.CellX(center.X - pad), x1 = _hash.CellX(center.X + pad);
        int z0 = _hash.CellZ(center.Z - pad), z1 = _hash.CellZ(center.Z + pad);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                foreach (int s in _hash.CellItems(cz * _hash.CellsX + cx))
                {
                    if (_activeIndex[s] < 0 || State[s] != CorpseState.Active) continue;
                    float rr = radius + _types[TypeId[s]].CorpseRadius;
                    if (Position[s].DistanceSquaredTo(center) > rr * rr) continue;
                    if (n == results.Length) return n;
                    results[n++] = s;
                }
        return n;
    }

    /// <inheritdoc/>
    public float PileHeightAt(float x, float z, float radius)
    {
        if (Count == 0) return 0f;
        var hf = _world.HeightField;
        float ground = hf?.Sample(x, z) ?? 0f;
        float best = 0f;
        float pad = radius + _maxRadius;
        int x0 = _hash.CellX(x - pad), x1 = _hash.CellX(x + pad);
        int z0 = _hash.CellZ(z - pad), z1 = _hash.CellZ(z + pad);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                foreach (int s in _hash.CellItems(cz * _hash.CellsX + cx))
                {
                    if (_activeIndex[s] < 0) continue;
                    ref readonly var type = ref _types[TypeId[s]];
                    var p = Position[s];
                    float rr = radius + type.CorpseRadius;
                    float dx = p.X - x, dz = p.Z - z, d2 = dx * dx + dz * dz;
                    if (d2 > rr * rr) continue;
                    // Rounded top: full height over the body, tapering to 0 at its edge.
                    float edge = 1f - MathF.Sqrt(d2) / rr;
                    float top = p.Y + type.CorpseThickness * 0.5f - ground;
                    float h = top * MathF.Min(1f, edge * 2f);
                    if (h > best) best = h;
                }
        return best;
    }

    // ---------------------------------------------------------------- tick

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        long start = Stopwatch.GetTimestamp();
        EnsureHash();
        _hash.Rebuild(Position, _active, Count);
        var hf = _world.HeightField;
        var flow = _world.Flow;
        var enemies = Enemies;

        for (int i = 0; i < Count; i++)
        {
            int s = _active[i];
            PrevPosition[s] = Position[s];
            PrevYaw[s] = Yaw[s];
            PrevRoll[s] = Roll[s];
        }

        // Backwards: freeing swap-removes the last active entry into index i (already processed).
        for (int i = Count - 1; i >= 0; i--)
        {
            int s = _active[i];
            ref readonly var type = ref _types[TypeId[s]];
            var pos = Position[s];
            var vel = Velocity[s];
            float half = type.CorpseThickness * 0.5f;

            if (State[s] == CorpseState.Sinking)
            {
                Timer[s] += dt;
                pos.Y -= type.CorpseThickness * 1.5f * dt / SinkSeconds;
                Position[s] = pos;
                if (Timer[s] >= SinkSeconds) Free(s);
                continue;
            }

            // Shoves: walking enemies nudge corpses along; mechs push them out of their footprint.
            if (enemies is not null && enemies.Count > 0) Shove(enemies, pos, type.CorpseRadius, ref vel);
            for (int k = 0; k < Pushers.Count; k++)
            {
                var pusher = Pushers[k];
                var pp = pusher.PusherPosition;
                if (pos.Y < pp.Y - 1f || pos.Y > pp.Y + pusher.PusherHeight) continue;
                float r = pusher.PusherRadius + type.CorpseRadius;
                float dx = pos.X - pp.X, dz = pos.Z - pp.Z, d2 = dx * dx + dz * dz;
                if (d2 >= r * r) continue;
                float d = MathF.Sqrt(d2);
                float ux = d > 1e-4f ? dx / d : 1f, uz = d > 1e-4f ? dz / d : 0f;
                MoveXZ(flow, ref pos, ux * (r - d), uz * (r - d));
                var pv = pusher.PusherVelocity;
                float along = pv.X * ux + pv.Z * uz;
                vel.X = ux * MathF.Max(1f, along) + pv.X * 0.3f;
                vel.Z = uz * MathF.Max(1f, along) + pv.Z * 0.3f;
                vel.Y = MathF.Max(vel.Y, 1f);
            }

            // Support: terrain, or the top of an older corpse underneath (piles). Neighbours also push apart.
            float ground = hf is not null ? hf.Sample(pos.X, pos.Z) + half : pos.Y;
            float support = ground;
            float pushX = 0f, pushZ = 0f;
            int used = 0, scanned = 0;
            int cx = _hash.CellX(pos.X), cz = _hash.CellZ(pos.Z);
            for (int z = Math.Max(0, cz - 1); z <= Math.Min(_hash.CellsZ - 1, cz + 1) && scanned < MaxSupportScan; z++)
                for (int x = Math.Max(0, cx - 1); x <= Math.Min(_hash.CellsX - 1, cx + 1) && scanned < MaxSupportScan; x++)
                    foreach (int o in _hash.CellItems(z * _hash.CellsX + x))
                    {
                        if (o == s || _activeIndex[o] < 0 || State[o] != CorpseState.Active) continue;
                        ref readonly var ot = ref _types[TypeId[o]];
                        var q = PrevPosition[o];
                        float contact = (type.CorpseRadius + ot.CorpseRadius) * 0.85f;
                        float dx = pos.X - q.X, dz = pos.Z - q.Z, d2 = dx * dx + dz * dz;
                        if (d2 >= contact * contact) continue;
                        if (++scanned > MaxSupportScan) break;
                        float d = MathF.Sqrt(d2);
                        if (Seq[o] < Seq[s] && d < contact * 0.75f)
                        {
                            // Rest on top of the older body (layer by thickness).
                            float top = q.Y + ot.CorpseThickness * 0.5f + half;
                            if (top > support) support = top;
                        }
                        else if (used < MaxNeighbours && MathF.Abs(q.Y - pos.Y) < type.CorpseThickness
                                 && !(Seq[o] > Seq[s] && d < contact * 0.75f)) // a newer body climbing onto me doesn't shove me out
                        {
                            // Same layer: slide apart.
                            float ux = d > 1e-4f ? dx / d : ((Seq[s] & 1) == 0 ? 1f : -1f), uz = d > 1e-4f ? dz / d : 0f;
                            float overlap = contact - d;
                            pushX += ux * overlap * 0.25f;
                            pushZ += uz * overlap * 0.25f;
                            used++;
                        }
                    }

            // Integrate. A body that rested last tick and still has support within a layer below it settles
            // down gently instead of free-falling, so small support changes in a dense pile don't pop it.
            float prevY = PrevPosition[s].Y;
            bool resting = vel.Y == 0f && prevY - support <= type.CorpseThickness;
            if (!resting) vel.Y -= Gravity * dt;
            MoveXZ(flow, ref pos, vel.X * dt + pushX, vel.Z * dt + pushZ, ref vel);
            if (resting) pos.Y = MathF.Max(MathF.Min(support, pos.Y), pos.Y - MaxSettleSpeed * dt);
            else pos.Y += vel.Y * dt;
            if (hf is not null)
            {
                ground = hf.Sample(pos.X, pos.Z) + half;
                if (support < ground) support = ground;
            }
            bool grounded = false;
            if (pos.Y <= support)
            {
                // Never below the terrain; lifted onto a pile by at most one layer per tick (no popping when
                // support shifts).
                float rise = MaxRiseSpeed * dt;
                pos.Y = MathF.Max(ground, MathF.Min(support, MathF.Max(pos.Y, prevY) + rise));
                vel.Y = vel.Y < -BounceSpeed ? -vel.Y * Bounce : 0f;
                grounded = vel.Y == 0f;
            }
            if (grounded)
            {
                float hs = MathF.Sqrt(vel.X * vel.X + vel.Z * vel.Z);
                float drop = GroundFriction * dt;
                if (hs <= drop) { vel.X = 0f; vel.Z = 0f; }
                else { vel.X -= vel.X / hs * drop; vel.Z -= vel.Z / hs * drop; }
                YawRate[s] *= MathF.Max(0f, 1f - 6f * dt);
                // Settle on its back (roll → π, wrapped), unless still spinning from a hit.
                RollRate[s] *= MathF.Max(0f, 1f - 6f * dt);
            }
            Yaw[s] += YawRate[s] * dt;
            Roll[s] += RollRate[s] * dt;
            if (grounded && MathF.Abs(RollRate[s]) < 1f)
            {
                float target = MathF.Round((Roll[s] - MathF.PI) / MathF.Tau) * MathF.Tau + MathF.PI;
                Roll[s] += (target - Roll[s]) * MathF.Min(1f, 8f * dt);
            }
            Position[s] = pos;
            Velocity[s] = vel;
            Timer[s] += dt;
        }
        LastTickMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static void Shove(EnemySim enemies, Vector3 pos, float radius, ref Vector3 vel)
    {
        var hash = enemies.Hash;
        int cx = hash.CellX(pos.X), cz = hash.CellZ(pos.Z);
        float pull = 0f, sx = 0f, sz = 0f;
        for (int z = Math.Max(0, cz - 1); z <= Math.Min(hash.CellsZ - 1, cz + 1); z++)
            for (int x = Math.Max(0, cx - 1); x <= Math.Min(hash.CellsX - 1, cx + 1); x++)
                foreach (int e in hash.CellItems(z * hash.CellsX + x))
                {
                    if (!enemies.IsAlive(e) || enemies.State[e] is not (EnemyState.Advancing or EnemyState.Engaging)) continue;
                    var ep = enemies.Position[e];
                    float r = radius + enemies.Types[enemies.TypeId[e]].Radius;
                    float dx = pos.X - ep.X, dz = pos.Z - ep.Z;
                    if (dx * dx + dz * dz >= r * r) continue;
                    var ev = enemies.Velocity[e];
                    sx += ev.X;
                    sz += ev.Z;
                    pull += 1f;
                }
        if (pull == 0f) return;
        // Drift toward a share of the walkers' average velocity.
        float tx = sx / pull * 0.4f, tz = sz / pull * 0.4f;
        vel.X += (tx - vel.X) * EnemyShove;
        vel.Z += (tz - vel.Z) * EnemyShove;
    }

    private static void MoveXZ(Bulwark.Sim.Flow.FlowFieldSnapshot? flow, ref Vector3 pos, float mx, float mz)
    {
        var dummy = Vector3.Zero;
        MoveXZ(flow, ref pos, mx, mz, ref dummy);
    }

    /// <summary>Per-axis move against the flow field's solid cells (like enemies); blocked axes stop.</summary>
    private static void MoveXZ(Bulwark.Sim.Flow.FlowFieldSnapshot? flow, ref Vector3 pos, float mx, float mz, ref Vector3 vel)
    {
        if (flow is null)
        {
            pos.X += mx;
            pos.Z += mz;
            return;
        }
        float nx = pos.X + mx;
        if (flow.IsSolidAt(nx, pos.Z)) vel.X = -vel.X * 0.2f;
        else pos.X = nx;
        float nz = pos.Z + mz;
        if (flow.IsSolidAt(pos.X, nz)) vel.Z = -vel.Z * 0.2f;
        else pos.Z = nz;
    }

    private void EnsureHash()
    {
        if (_hashWorldVersion == _world.Version) return;
        _hashWorldVersion = _world.Version;
        if (_world.HeightField is { } hf)
            _hash = new SpatialHash(hf.OriginX, hf.OriginZ, hf.MaxX, hf.MaxZ, CellSize, Capacity);
    }
}
