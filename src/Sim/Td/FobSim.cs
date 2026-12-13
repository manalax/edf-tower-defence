namespace Bulwark.Sim.Td;

using System;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>FOB and built-in turret tunables (pure copy of <c>FobDef</c>, F3.1).</summary>
public readonly record struct FobStats
{
    public string Id { get; init; }
    public float MaxHp { get; init; }
    public float KineticArmour { get; init; }
    public float EnergyArmour { get; init; }
    public Vector2 HalfExtents { get; init; }
    public float Height { get; init; }
    public Vector3 TurretOffset { get; init; }
    public float TurretHp { get; init; }
    public float TurretRange { get; init; }
    public float TurretFireInterval { get; init; }
    public float TurretDamage { get; init; }
    public float TurretProjectileSpeed { get; init; }

    /// <summary>Random cone half-angle per shot, rad.</summary>
    public float TurretSpread { get; init; }

    public float TurretImpulse { get; init; }
    public float TurretRetargetInterval { get; init; }

    /// <summary>rad/s.</summary>
    public float TurretTurnRate { get; init; }

    public float TurretRadius { get; init; }
    public float TurretHeight { get; init; }

    public static FobStats Default => new()
    {
        Id = "fob.default", MaxHp = 20000f, HalfExtents = new Vector2(9f, 7f), Height = 6f, TurretOffset = new Vector3(0f, 16f, 0f),
        TurretHp = 3000f, TurretRange = 45f, TurretFireInterval = 0.25f, TurretDamage = 45f, TurretProjectileSpeed = 300f,
        TurretSpread = Mathf.DegToRad(1f), TurretImpulse = 1.5f, TurretRetargetInterval = 0.2f, TurretTurnRate = Mathf.DegToRad(240f),
        TurretRadius = 1.2f, TurretHeight = 2f,
    };
}

public readonly record struct FobDamaged(float Amount, Vector3 HitPoint, Vector3 FromDirection, float HpAfter);

public readonly record struct FobDestroyed(Vector3 Position);

public readonly record struct FobTurretDamaged(float Amount, Vector3 HitPoint, float HpAfter);

public readonly record struct FobTurretDestroyed(Vector3 Position);

/// <summary>
/// The FOB (F3.1, GDD §6.1): a box-footprint aggro target (kind Fob) with HP, and its built-in light turret (kind
/// Turret, which no current enemy lists, but splash and stray hits still land). The turret picks the in-range enemy
/// closest to the FOB, slews to it and fires player-pool rounds owned by <see cref="OwnerId"/>. Pure C#; the FOB's
/// position comes from <see cref="SimWorld.Goal"/> (set by the level's <c>MapRuntime</c>).
/// </summary>
public sealed class FobSim : ISimTickable
{
    /// <summary>After mech weapons (+50), before projectiles move (+100).</summary>
    public const int TickOrder = 60;

    /// <summary>Projectile owner id for turret rounds: kills count, player hit-confirm doesn't.</summary>
    public const int OwnerId = -2;

    /// <summary>Aggro target ids (players use their peer id, ≥ 1).</summary>
    public const int FobTargetId = 1_000_001, TurretTargetId = 1_000_002;

    /// <summary>The turret fires when its aim is within this of the lead point, rad.</summary>
    public const float FireCone = 4f * MathF.PI / 180f;

    /// <summary>Rounding radius of the FOB footprint, m (melee reach is measured from it).</summary>
    public const float AttackSkin = 1f;

    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private readonly int[] _inRange = new int[512];
    private uint _rng = 0x9E3779B9u;
    private Vector3? _registeredAt;

    public FobSim(SimWorld world, EventBus? events, FobStats stats)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        Stats = stats;
        Fob = new FobTarget(this);
        Turret = new TurretTarget(this);
        Reset();
    }

    public FobStats Stats { get; }

    public AggroTargets? Targets { get; set; }

    public EnemySim? Enemies { get; set; }

    public ProjectilePool? Pool { get; set; }

    public CombatRules Rules { get; set; } = CombatRules.Default;

    public FobTarget Fob { get; }

    public TurretTarget Turret { get; }

    /// <summary>True while a map with an FOB is loaded.</summary>
    public bool Active => _registeredAt is not null;

    public Vector3 Position { get; private set; }

    public float Hp { get; private set; }

    public float TurretHp { get; private set; }

    public bool Destroyed => Hp <= 0f;

    public bool TurretDestroyed => TurretHp <= 0f;

    public Vector3 TurretPosition => Position + Stats.TurretOffset;

    /// <summary>Turret aim, rad (yaw about +Y from −Z, pitch up positive).</summary>
    public float TurretYaw { get; private set; }

    public float TurretPitch { get; private set; }

    /// <summary>Net id of the enemy the turret is tracking (0 = none).</summary>
    public int TurretTargetNetId { get; private set; }

    public long TurretShots { get; private set; }

    /// <summary>Sim seconds since the FOB last took damage (∞ if never).</summary>
    public double SecondsSinceDamaged { get; private set; } = double.PositiveInfinity;

    /// <summary>Unit direction of the last hit on the FOB (attacker → FOB).</summary>
    public Vector3 LastHitDirection { get; private set; }

    private float _fireCooldown;
    private float _retargetIn;

    /// <summary>Full HP, turret repaired, untargeted (mission restart).</summary>
    public void Reset()
    {
        Hp = Stats.MaxHp;
        TurretHp = Stats.TurretHp;
        TurretTargetNetId = 0;
        TurretShots = 0;
        _fireCooldown = 0f;
        _retargetIn = 0f;
        SecondsSinceDamaged = double.PositiveInfinity;
        if (_registeredAt is not null && Targets is not null)
        {
            Targets.Add(Fob);
            Targets.Add(Turret);
        }
    }

    public void SimTick(long tick, float dt)
    {
        SyncWithMap();
        if (!Active) return;
        SecondsSinceDamaged += dt;
        if (!TurretDestroyed && !Destroyed) StepTurret(dt);
    }

    /// <summary>Registers the FOB targets while the world has a goal (the FOB); follows map changes.</summary>
    private void SyncWithMap()
    {
        var goal = _world.Goal;
        if (goal == _registeredAt) return;
        if (Targets is not null)
        {
            Targets.Remove(Fob);
            Targets.Remove(Turret);
        }
        _registeredAt = goal;
        if (goal is not { } g) return;
        Position = g;
        TurretYaw = 0f;
        TurretPitch = 0f;
        if (Targets is not null)
        {
            if (!Destroyed) Targets.Add(Fob);
            if (!TurretDestroyed) Targets.Add(Turret);
        }
    }

    private void StepTurret(float dt)
    {
        var enemies = Enemies;
        if (enemies is null || Pool is null) return;
        var muzzle = TurretPosition + new Vector3(0f, Stats.TurretHeight * 0.6f, 0f);

        _retargetIn -= dt;
        int slot = TurretTargetNetId != 0 ? enemies.SlotOf((ushort)TurretTargetNetId) : -1;
        if (slot >= 0 && HorizontalDistance(enemies.Position[slot], muzzle) > Stats.TurretRange) slot = -1;
        if (_retargetIn <= 0f || slot < 0)
        {
            _retargetIn = Stats.TurretRetargetInterval;
            slot = PickTarget(enemies, muzzle);
            TurretTargetNetId = slot >= 0 ? enemies.NetId[slot] : 0;
        }
        _fireCooldown = MathF.Max(0f, _fireCooldown - dt);
        if (slot < 0) return;

        var aimPoint = Ballistics.InterceptPoint(muzzle, enemies.Position[slot], enemies.Velocity[slot], Stats.TurretProjectileSpeed);
        var to = aimPoint - muzzle;
        float wantYaw = MathF.Atan2(-to.X, -to.Z);
        float wantPitch = MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z));
        float step = Stats.TurretTurnRate * dt;
        TurretYaw = Mathf.Wrap(TurretYaw + Math.Clamp(AngleDelta(TurretYaw, wantYaw), -step, step), -MathF.PI, MathF.PI);
        TurretPitch += Math.Clamp(wantPitch - TurretPitch, -step, step);
        bool aligned = MathF.Abs(AngleDelta(TurretYaw, wantYaw)) < FireCone && MathF.Abs(wantPitch - TurretPitch) < FireCone;
        if (!aligned || _fireCooldown > 0f) return;

        _fireCooldown += Stats.TurretFireInterval;
        var dir = Basis.FromEuler(new Vector3(TurretPitch, TurretYaw, 0f)) * Vector3.Forward;
        dir = Spread(dir, Stats.TurretSpread);
        Pool.Spawn(new ProjectileSpawn
        {
            Position = muzzle + dir * MuzzleClearance(dir),
            Velocity = dir * Stats.TurretProjectileSpeed,
            Lifetime = Stats.TurretRange * 1.5f / Stats.TurretProjectileSpeed,
            Damage = Stats.TurretDamage,
            DamageType = (byte)Bulwark.Mech.DamageType.Kinetic,
            OwnerId = OwnerId,
            Impulse = Stats.TurretImpulse,
            VisualId = 0,
        });
        TurretShots++;
    }

    /// <summary>The live enemy within range that is closest to the FOB centre.</summary>
    private int PickTarget(EnemySim enemies, Vector3 muzzle)
    {
        int n = enemies.EnemiesInRadius(muzzle, Stats.TurretRange, _inRange);
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            int s = _inRange[i];
            if (!enemies.IsAlive(s)) continue;
            var p = enemies.Position[s];
            if (HiddenByBunker(muzzle, p)) continue; // wall-huggers are in the roof's dead zone
            float dx = p.X - Position.X, dz = p.Z - Position.Z, d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best;
    }

    /// <summary>
    /// How far along <paramref name="dir"/> the round starts: clear of the tower the turret sits on (its column is
    /// ~2 m from the turret centre), so steep shots at targets near the bunker don't hit the FOB's own tower.
    /// </summary>
    private static float MuzzleClearance(Vector3 dir)
    {
        float horiz = MathF.Sqrt(dir.X * dir.X + dir.Z * dir.Z);
        return Math.Clamp(2.4f / MathF.Max(horiz, 0.05f), 1.5f, 12f);
    }

    /// <summary>True if the line from the turret to <paramref name="p"/> passes through the bunker block.</summary>
    private bool HiddenByBunker(Vector3 muzzle, Vector3 p)
    {
        var half = Stats.HalfExtents;
        if (half == Vector2.Zero) return false;
        // Shrink a little so a target standing right at a corner still counts as visible over the edge.
        var shrunk = new Vector2(MathF.Max(0f, half.X - 0.2f), MathF.Max(0f, half.Y - 0.2f));
        return EnemyProjectiles.SegmentRoundedBox(muzzle, p, Position, shrunk, 0f, Stats.Height, out float t) && t < 0.98f;
    }

    private Vector3 Spread(Vector3 dir, float cone)
    {
        if (cone <= 0f) return dir;
        float a = NextFloat() * MathF.Tau, r = MathF.Sqrt(NextFloat()) * cone;
        var side = MathF.Abs(dir.Y) < 0.99f ? dir.Cross(Vector3.Up).Normalized() : Vector3.Right;
        var up = side.Cross(dir);
        return (dir + (side * MathF.Cos(a) + up * MathF.Sin(a)) * MathF.Tan(r)).Normalized();
    }

    private float NextFloat()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng >> 8) * (1f / 16777216f);
    }

    private static float AngleDelta(float from, float to) => Mathf.Wrap(to - from, -MathF.PI, MathF.PI);

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    internal void DamageFob(in DamageResult r, Vector3 hitPoint, Vector3 fromDir)
    {
        if (Destroyed || r.Damage <= 0f) return;
        Hp = MathF.Max(0f, Hp - r.Damage);
        SecondsSinceDamaged = 0;
        LastHitDirection = fromDir;
        _events?.Publish(new FobDamaged(r.Damage, hitPoint, fromDir, Hp));
        if (Hp > 0f) return;
        Targets?.Remove(Fob);
        Targets?.Remove(Turret);
        _events?.Publish(new FobDestroyed(Position));
    }

    internal void DamageTurret(in DamageResult r, Vector3 hitPoint)
    {
        if (TurretDestroyed || r.Damage <= 0f) return;
        TurretHp = MathF.Max(0f, TurretHp - r.Damage);
        _events?.Publish(new FobTurretDamaged(r.Damage, hitPoint, TurretHp));
        if (TurretHp > 0f) return;
        TurretTargetNetId = 0;
        Targets?.Remove(Turret);
        _events?.Publish(new FobTurretDestroyed(TurretPosition));
    }

    /// <summary>The FOB bunker as an aggro target: a rounded box, kind Fob, a Structure for damage rules.</summary>
    public sealed class FobTarget : IAggroTarget
    {
        private readonly FobSim _fob;

        internal FobTarget(FobSim fob) => _fob = fob;

        public int TargetId => FobTargetId;
        public TargetKind Kind => TargetKind.Fob;
        public Vector3 FeetPosition => _fob.Position;
        /// <summary>Attack skin around the bunker walls: enemies reach it from just outside the solid flow cells.</summary>
        public float BodyRadius => AttackSkin;
        public float BodyHeight => _fob.Stats.Height;
        public Vector3 Velocity => Vector3.Zero;
        public bool IsAlive => _fob.Active && !_fob.Destroyed;
        public float KineticArmour => _fob.Stats.KineticArmour;
        public float EnergyArmour => _fob.Stats.EnergyArmour;
        public CombatantKind CombatKind => CombatantKind.Structure;
        public Vector2 FootprintHalfExtents => _fob.Stats.HalfExtents;

        public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) =>
            _fob.DamageFob(result, hitPoint, fromDir);
    }

    /// <summary>The built-in turret as an aggro target: kind Turret (unlisted by current enemies), a Structure.</summary>
    public sealed class TurretTarget : IAggroTarget
    {
        private readonly FobSim _fob;

        internal TurretTarget(FobSim fob) => _fob = fob;

        public int TargetId => TurretTargetId;
        public TargetKind Kind => TargetKind.Turret;
        public Vector3 FeetPosition => _fob.TurretPosition;
        public float BodyRadius => _fob.Stats.TurretRadius;
        public float BodyHeight => _fob.Stats.TurretHeight;
        public Vector3 Velocity => Vector3.Zero;
        public bool IsAlive => _fob.Active && !_fob.TurretDestroyed && !_fob.Destroyed;
        public float KineticArmour => 0f;
        public float EnergyArmour => 0f;
        public CombatantKind CombatKind => CombatantKind.Structure;

        public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) =>
            _fob.DamageTurret(result, hitPoint);
    }
}
