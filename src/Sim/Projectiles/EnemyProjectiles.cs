namespace Bulwark.Sim.Projectiles;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>Parameters for one enemy shot (F2.7).</summary>
public struct EnemyProjectileSpawn
{
    public Vector3 Position;
    public Vector3 Velocity;

    /// <summary>Downward acceleration, m/s².</summary>
    public float Gravity;

    public float Lifetime;
    public float Damage;
    public Bulwark.Mech.DamageType DamageType;
    public float Splash;
    public float Impulse;
    public byte Visual;

    /// <summary>Shooter's NetId (never blocks its own shot at launch).</summary>
    public ushort Owner;
}

public enum EnemyImpactSurface : byte
{
    Terrain = 0,
    Static = 1,
    Mech = 2,
    Corpse = 3,
    Enemy = 4,
}

/// <summary>An enemy shot left the muzzle (replicated as a spawn event in M6; the dodge test listens).</summary>
public readonly record struct EnemyProjectileLaunched(Vector3 Position, Vector3 Velocity, byte Visual, ushort Owner);

/// <summary>An enemy shot hit something (VFX).</summary>
public readonly record struct EnemyProjectileImpact(Vector3 Position, Vector3 Normal, EnemyImpactSurface Surface, byte Visual);

/// <summary>Who launches enemy shots (EnemySim → EnemyProjectiles).</summary>
public interface IEnemyProjectileSpawner
{
    /// <returns>False if the pool is full.</returns>
    bool Launch(in EnemyProjectileSpawn spawn);
}

/// <summary>
/// Enemy projectiles (F2.7, ARCHITECTURE §6): a lean struct-of-arrays pool for up to 10,000 live arcing shots,
/// never one node each. Per tick: integrate, then the nearest hit along the swept segment among the heightfield
/// (fast reject when both ends are well above it), static props (the flow field's coarse solid grid, below each
/// prop's top), mechs (vertical cylinders from the aggro-target list) and, only for low shots, corpses and
/// enemies (spatial hashes; enemies block but take no damage). Mech damage goes through
/// <see cref="DamageResolver"/>; splash damages mechs in range and knocks corpses. Allocation-free per tick.
/// </summary>
public sealed class EnemyProjectiles : ISimTickable, IEnemyProjectileSpawner
{
    /// <summary>After player projectiles (+100).</summary>
    public const int TickOrder = 110;

    public const int DefaultCapacity = 10_000;

    /// <summary>Shots lower than this above the ground also test corpses and enemies, m.</summary>
    public const float LowShotHeight = 3f;

    /// <summary>The shooter can't block its own shot this long after launch, s.</summary>
    public const float OwnerGrace = 0.3f;

    public readonly Vector3[] Position;
    public readonly Vector3[] PrevPosition;
    public readonly Vector3[] Velocity;
    public readonly float[] Gravity;
    public readonly float[] TimeLeft;
    public readonly float[] Age;
    public readonly float[] Damage;
    public readonly Bulwark.Mech.DamageType[] DamageType;
    public readonly float[] Splash;
    public readonly float[] Impulse;
    public readonly byte[] Visual;
    public readonly ushort[] Owner;

    /// <summary>Terrain height under each projectile at its last position (saves one sample per tick).</summary>
    public readonly float[] Ground;

    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private readonly int[] _splashBuf = new int[64];

    // Per-tick snapshot of aggro targets (no interface/interop calls per projectile).
    private IAggroTarget[] _tRef = new IAggroTarget[8];
    private Vector3[] _tFeet = new Vector3[8];
    private float[] _tRadius = new float[8];
    private float[] _tHeight = new float[8];
    private Vector2[] _tHalf = new Vector2[8];

    /// <summary>
    /// Extra hit radius for box-footprint targets (the FOB, F3.1): its walls are also static props whose solid cells
    /// reach ~1.8 m out, so the target must be hit first for the FOB to take the damage.
    /// </summary>
    public const float FootprintHitMargin = 1f;
    private int _tCount;

    public EnemyProjectiles(SimWorld world, EventBus? events, int capacity = DefaultCapacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        Capacity = capacity;
        Position = new Vector3[capacity];
        PrevPosition = new Vector3[capacity];
        Velocity = new Vector3[capacity];
        Gravity = new float[capacity];
        TimeLeft = new float[capacity];
        Age = new float[capacity];
        Damage = new float[capacity];
        DamageType = new Bulwark.Mech.DamageType[capacity];
        Splash = new float[capacity];
        Impulse = new float[capacity];
        Visual = new byte[capacity];
        Owner = new ushort[capacity];
        Ground = new float[capacity];
    }

    public int Capacity { get; }

    public int Count { get; private set; }

    public long Dropped { get; private set; }

    public long TotalLaunched { get; private set; }

    public long TotalImpacts { get; private set; }

    /// <summary>Glob hits on structures (the FOB, F3.1).</summary>
    public long StructureHits { get; private set; }

    public long MechHits { get; private set; }

    public double LastTickMs { get; private set; }

    public AggroTargets? Targets { get; set; }

    public EnemySim? Enemies { get; set; }

    public CorpseSim? Corpses { get; set; }

    public CombatRules Rules { get; set; } = CombatRules.Default;

    /// <summary>Storage index of the i-th live projectile. The pool is dense (live entries occupy 0..Count−1), so
    /// this is i; kept for symmetry with the other pools.</summary>
    public int ActiveSlot(int i) => i;

    public bool Launch(in EnemyProjectileSpawn s)
    {
        if (Count == Capacity)
        {
            Dropped++;
            return false;
        }
        int slot = Count++;
        Position[slot] = PrevPosition[slot] = s.Position;
        Velocity[slot] = s.Velocity;
        Gravity[slot] = s.Gravity;
        TimeLeft[slot] = s.Lifetime;
        Age[slot] = 0f;
        Damage[slot] = s.Damage;
        DamageType[slot] = s.DamageType;
        Splash[slot] = s.Splash;
        Impulse[slot] = s.Impulse;
        Visual[slot] = s.Visual;
        Owner[slot] = s.Owner;
        Ground[slot] = _world.HeightField?.Sample(s.Position.X, s.Position.Z) ?? float.NegativeInfinity;
        TotalLaunched++;
        _events?.Publish(new EnemyProjectileLaunched(s.Position, s.Velocity, s.Visual, s.Owner));
        return true;
    }

    public void Clear()
    {
        Count = 0;
    }

    /// <summary>Removes entry <paramref name="index"/> by moving the last live entry into it (dense storage: the
    /// per-tick loop streams memory in order instead of chasing scattered slots).</summary>
    private void Free(int index)
    {
        int last = --Count;
        if (index == last) return;
        Position[index] = Position[last];
        PrevPosition[index] = PrevPosition[last];
        Velocity[index] = Velocity[last];
        Gravity[index] = Gravity[last];
        TimeLeft[index] = TimeLeft[last];
        Age[index] = Age[last];
        Damage[index] = Damage[last];
        DamageType[index] = DamageType[last];
        Splash[index] = Splash[last];
        Impulse[index] = Impulse[last];
        Visual[index] = Visual[last];
        Owner[index] = Owner[last];
        Ground[index] = Ground[last];
    }

    public void SimTick(long tick, float dt) => Step(dt);

    /// <summary>Optional worker threads for the detection phase (set by the bootstrap; null = single-threaded).</summary>
    public WorkerPool? Workers { get; set; }

    // Per-entry detection results (phase 1 → phase 2).
    private float[] _hitT = Array.Empty<float>();
    private EnemyImpactSurface[] _hitSurface = Array.Empty<EnemyImpactSurface>();
    private Vector3[] _hitNormal = Array.Empty<Vector3>();
    private int[] _hitTarget = Array.Empty<int>();
    private int[] _hitCorpse = Array.Empty<int>();

    // Phase-1 inputs for the current tick (read-only while the workers run).
    private float _dt, _tickMaxTop, _cellSize;
    private HeightField? _hf;
    private Bulwark.Sim.Flow.FlowFieldSnapshot? _flow;
    private DetectJob? _detect;

    private sealed class DetectJob : IParallelRange
    {
        private readonly EnemyProjectiles _owner;

        public DetectJob(EnemyProjectiles owner) => _owner = owner;

        public void Execute(int start, int end)
        {
            for (int i = start; i < end; i++) _owner.Detect(i);
        }
    }

    /// <summary>
    /// One tick: phase 1 integrates every projectile and finds its nearest hit (independent per entry, read-only on
    /// shared state, so it runs on the worker pool); phase 2 applies impacts and frees entries in index order on the
    /// sim thread (damage, events). Deterministic regardless of thread count.
    /// </summary>
    public void Step(float dt)
    {
        long start = Stopwatch.GetTimestamp();
        SnapshotTargets();
        if (_hitT.Length < Capacity)
        {
            _hitT = new float[Capacity];
            _hitSurface = new EnemyImpactSurface[Capacity];
            _hitNormal = new Vector3[Capacity];
            _hitTarget = new int[Capacity];
            _hitCorpse = new int[Capacity];
        }
        _dt = dt;
        _hf = _world.HeightField;
        _flow = _world.Flow;
        _tickMaxTop = MaxStaticTop(_flow);
        _cellSize = _flow?.Grid.CellSize ?? 2f;
        _detect ??= new DetectJob(this);
        int count = Count;
        if (Workers is { } pool) pool.Run(_detect, count, 1024);
        else _detect.Execute(0, count);

        // Phase 2 (serial, backwards: Free moves the last entry — already handled — into index i).
        for (int i = count - 1; i >= 0; i--)
        {
            if (_hitT[i] <= 1f)
            {
                var from = PrevPosition[i];
                var point = from + (Position[i] - from) * _hitT[i];
                Impact(i, point, _hitNormal[i], _hitSurface[i], _hitTarget[i], _hitCorpse[i], Velocity[i]);
                Free(i);
            }
            else if (TimeLeft[i] <= 0f)
            {
                Free(i);
            }
        }
        LastTickMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>Phase 1 for entry <paramref name="s"/>: integrate (exact parabola) and find the nearest hit.</summary>
    private void Detect(int s)
    {
        float dt = _dt;
        var hf = _hf;
        var flow = _flow;
        var enemies = Enemies;
        var corpses = Corpses;
        var from = Position[s];
        var vel = Velocity[s];
        float g = Gravity[s];
        var to = from + vel * dt + new Vector3(0f, -0.5f * g * dt * dt, 0f);
        vel.Y -= g * dt;
        PrevPosition[s] = from;
        Position[s] = to;
        Velocity[s] = vel;
        TimeLeft[s] -= dt;
        Age[s] += dt;

        float bestT = float.MaxValue;
        var surface = EnemyImpactSurface.Terrain;
        Vector3 normal = Vector3.Up;
        int hitTarget = -1, hitCorpse = -1;
        float groundTo = 0f;
        float segH = MathF.Abs(to.X - from.X) + MathF.Abs(to.Z - from.Z);

        // Terrain: skip the march when both ends are well above the ground (segments are ~1.3 m).
        if (hf is not null)
        {
            float groundFrom = Ground[s];
            groundTo = hf.Sample(to.X, to.Z);
            Ground[s] = groundTo;
            float margin = segH + 0.05f;
            if ((from.Y < groundFrom + margin || to.Y < groundTo + margin) && hf.IntersectSegment(from, to, out float tt))
            {
                bestT = tt;
                var p = from + (to - from) * tt;
                normal = hf.Normal(p.X, p.Z);
            }
        }

        // Static props: coarse grid, below each prop's top (only when low enough to touch any prop; the midpoint too
        // for segments longer than a cell).
        if (flow is not null && MathF.Min(from.Y, to.Y) < _tickMaxTop)
        {
            if (segH > _cellSize)
            {
                var mid = (from + to) * 0.5f;
                if (bestT > 0.5f && flow.BlocksProjectileAt(mid.X, mid.Y, mid.Z)) { bestT = 0.5f; surface = EnemyImpactSurface.Static; normal = -vel.Normalized(); }
            }
            if (bestT > 1f && flow.BlocksProjectileAt(to.X, to.Y, to.Z)) { bestT = 1f; surface = EnemyImpactSurface.Static; normal = -vel.Normalized(); }
        }

        // Mechs: vertical cylinders (cheap reach check first). Box footprints (the FOB): rounded boxes.
        for (int k = 0; k < _tCount; k++)
        {
            var f = _tFeet[k];
            if (_tHalf[k] != Vector2.Zero)
            {
                if (SegmentRoundedBox(from, to, f, _tHalf[k], _tRadius[k] + FootprintHitMargin, _tHeight[k], out float bt) && bt < bestT)
                {
                    bestT = bt;
                    hitTarget = k;
                    surface = EnemyImpactSurface.Static;
                    normal = -vel.Normalized();
                }
                continue;
            }
            float reach = _tRadius[k] + segH;
            float rx = to.X - f.X, rz = to.Z - f.Z;
            if (rx * rx + rz * rz > reach * reach) continue;
            if (SegmentCylinder(from, to, f, _tRadius[k], _tHeight[k], out float ct) && ct < bestT)
            {
                bestT = ct;
                hitTarget = k;
                surface = EnemyImpactSurface.Mech;
                normal = -vel.Normalized();
            }
        }

        // Low shots only: corpses and enemies (bodies in the way). Read-only hash queries.
        if (to.Y < groundTo + LowShotHeight)
        {
            if (corpses is not null && corpses.Count > 0 && corpses.RaycastCorpses(from, to, out int cs, out float cpt) && cpt < bestT)
            {
                bestT = cpt;
                hitCorpse = cs;
                hitTarget = -1;
                surface = EnemyImpactSurface.Corpse;
                normal = -vel.Normalized();
            }
            if (enemies is not null && enemies.Count > 0 && enemies.RaycastEnemies(from, to, out int es, out float et) && et < bestT
                && !(enemies.NetId[es] == Owner[s] && Age[s] < OwnerGrace))
            {
                bestT = et;
                hitCorpse = -1;
                hitTarget = -1;
                surface = EnemyImpactSurface.Enemy;
                normal = -vel.Normalized();
            }
        }

        _hitT[s] = bestT;
        _hitSurface[s] = surface;
        _hitNormal[s] = normal;
        _hitTarget[s] = hitTarget;
        _hitCorpse[s] = hitCorpse;
    }

    private void Impact(int s, Vector3 point, Vector3 normal, EnemyImpactSurface surface, int hitTarget, int hitCorpse, Vector3 vel)
    {
        TotalImpacts++;
        float speed = vel.Length();
        var dir = speed > 1e-4f ? vel / speed : Vector3.Down;
        var horizontal = new Vector3(dir.X, 0f, dir.Z);
        horizontal = horizontal.LengthSquared() > 1e-6f ? horizontal.Normalized() : Vector3.Forward;
        if (hitTarget >= 0)
        {
            ApplyToTarget(hitTarget, Damage[s], DamageType[s], Impulse[s], point, horizontal);
            if (_tRef[hitTarget].CombatKind == CombatantKind.Player) MechHits++;
            else StructureHits++;
        }
        if (hitCorpse >= 0 && Corpses is { } c)
            c.ApplyDamage(hitCorpse, Damage[s], Impulse[s], dir);

        float splash = Splash[s];
        if (splash > 0f)
        {
            for (int k = 0; k < _tCount; k++)
            {
                if (k == hitTarget) continue;
                float d = _tHalf[k] != Vector2.Zero
                    ? Bulwark.Sim.Combat.AggroGeometry.DistanceToVolume(point, _tFeet[k], _tHalf[k], _tRadius[k] + FootprintHitMargin, _tHeight[k])
                    : DistanceToCylinder(point, _tFeet[k], _tRadius[k], _tHeight[k]);
                float f = DamageResolver.SplashFraction(d, splash, Rules);
                if (f <= 0f) continue;
                var away = _tFeet[k] - point;
                away.Y = 0f;
                ApplyToTarget(k, Damage[s] * f, DamageType[s], Impulse[s] * f, point, away.LengthSquared() > 1e-6f ? away.Normalized() : horizontal);
            }
            if (Corpses is { } corpses && corpses.Count > 0)
            {
                int n = corpses.CorpsesInRadius(point, splash, _splashBuf);
                for (int k = 0; k < n; k++)
                {
                    int cs = _splashBuf[k];
                    if (cs == hitCorpse || !corpses.IsAlive(cs)) continue;
                    var away = corpses.Position[cs] - point;
                    float d = away.Length();
                    corpses.ApplyDamage(cs, 0f, Impulse[s] * DamageResolver.SplashFraction(d, splash, Rules), d > 1e-4f ? away / d : Vector3.Up);
                }
            }
        }
        _events?.Publish(new EnemyProjectileImpact(point, normal, surface, Visual[s]));
    }

    private void ApplyToTarget(int k, float damage, Bulwark.Mech.DamageType type, float impulse, Vector3 point, Vector3 fromDir)
    {
        var target = _tRef[k];
        var e = new DamageEvent
        {
            Attacker = CombatantKind.Enemy,
            Victim = target.CombatKind,
            Damage = damage,
            Type = type,
            KineticArmour = target.KineticArmour,
            EnergyArmour = target.EnergyArmour,
            Impulse = impulse,
        };
        var r = DamageResolver.Resolve(in e, Rules);
        target.ApplyDamage(in r, point, fromDir, 0);
    }

    private float[]? _topArray;
    private float _maxTop = float.PositiveInfinity;

    /// <summary>Highest static top on the map (cached per prop-height array); +∞ if unknown.</summary>
    private float MaxStaticTop(Bulwark.Sim.Flow.FlowFieldSnapshot? flow)
    {
        if (flow is null) return float.NegativeInfinity;
        if (flow.StaticTop is not { } tops) return float.PositiveInfinity;
        if (ReferenceEquals(tops, _topArray)) return _maxTop;
        float m = float.NegativeInfinity;
        foreach (float t in tops) if (t > m) m = t;
        _topArray = tops;
        _maxTop = m;
        return m;
    }

    private void SnapshotTargets()
    {
        _tCount = 0;
        var targets = Targets;
        if (targets is null) return;
        int n = targets.Count;
        if (n > _tRef.Length)
        {
            int cap = Math.Max(n, _tRef.Length * 2);
            Array.Resize(ref _tRef, cap);
            Array.Resize(ref _tFeet, cap);
            Array.Resize(ref _tRadius, cap);
            Array.Resize(ref _tHeight, cap);
            Array.Resize(ref _tHalf, cap);
        }
        for (int i = 0; i < n; i++)
        {
            var t = targets[i];
            if (!t.IsAlive) continue;
            int k = _tCount++;
            _tRef[k] = t;
            _tFeet[k] = t.FeetPosition;
            _tRadius[k] = t.BodyRadius;
            _tHeight[k] = t.BodyHeight;
            _tHalf[k] = t.FootprintHalfExtents;
        }
    }

    /// <summary>First t ∈ [0, 1] where the segment enters a rounded-box volume (bisection; segments are short).</summary>
    public static bool SegmentRoundedBox(Vector3 from, Vector3 to, Vector3 feet, Vector2 half, float radius, float height, out float t)
    {
        t = 0f;
        if (Bulwark.Sim.Combat.AggroGeometry.DistanceToVolume(from, feet, half, radius, height) <= 0f) return true;
        if (Bulwark.Sim.Combat.AggroGeometry.DistanceToVolume(to, feet, half, radius, height) > 0f) return false;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 8; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (Bulwark.Sim.Combat.AggroGeometry.DistanceToVolume(from + (to - from) * mid, feet, half, radius, height) <= 0f) hi = mid;
            else lo = mid;
        }
        t = hi;
        return true;
    }

    /// <summary>First t ∈ [0, 1] where the segment enters a vertical cylinder (feet, radius, height).</summary>
    public static bool SegmentCylinder(Vector3 from, Vector3 to, Vector3 feet, float radius, float height, out float t)
    {
        t = 0f;
        float topY = feet.Y + height;
        if ((from.Y < feet.Y && to.Y < feet.Y) || (from.Y > topY && to.Y > topY)) return false;
        float dx = to.X - from.X, dz = to.Z - from.Z;
        float mx = from.X - feet.X, mz = from.Z - feet.Z;
        float a = dx * dx + dz * dz;
        float b = mx * dx + mz * dz;
        float c = mx * mx + mz * mz - radius * radius;
        float tEnter;
        if (c <= 0f) tEnter = 0f; // starts inside the circle
        else
        {
            if (a < 1e-9f || b > 0f) return false;
            float disc = b * b - a * c;
            if (disc < 0f) return false;
            tEnter = (-b - MathF.Sqrt(disc)) / a;
            if (tEnter > 1f) return false;
        }
        // Inside the circle from tEnter on; find where it's also within the height band.
        float tExit = 1f;
        if (a > 1e-9f)
        {
            float disc = b * b - a * c;
            if (disc >= 0f) tExit = MathF.Min(1f, (-b + MathF.Sqrt(disc)) / a);
        }
        float dy = to.Y - from.Y;
        for (int k = 0; k < 2; k++)
        {
            float tc = k == 0 ? tEnter : tExit;
            float y = from.Y + dy * tc;
            if (y >= feet.Y && y <= topY) { t = tc; return true; }
        }
        // Crosses into the band between enter and exit (e.g. falling onto the top).
        if (MathF.Abs(dy) > 1e-6f)
        {
            float tTop = (topY - from.Y) / dy;
            if (tTop >= tEnter && tTop <= tExit) { t = tTop; return true; }
            float tBot = (feet.Y - from.Y) / dy;
            if (tBot >= tEnter && tBot <= tExit) { t = tBot; return true; }
        }
        return false;
    }

    /// <summary>Distance from a point to a vertical cylinder (0 inside).</summary>
    public static float DistanceToCylinder(Vector3 p, Vector3 feet, float radius, float height)
    {
        float dx = p.X - feet.X, dz = p.Z - feet.Z;
        float h = MathF.Max(0f, MathF.Sqrt(dx * dx + dz * dz) - radius);
        float v = p.Y < feet.Y ? feet.Y - p.Y : p.Y > feet.Y + height ? p.Y - (feet.Y + height) : 0f;
        return MathF.Sqrt(h * h + v * v);
    }
}
