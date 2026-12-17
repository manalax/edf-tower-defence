namespace Bulwark.Sim.Projectiles;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

public enum ImpactSurface : byte
{
    Terrain = 0,
    Static = 1,

    /// <summary>A lock target via the homing proximity fuse (training dummies; enemies report <see cref="Enemy"/>).</summary>
    Target = 2,

    /// <summary>A swarm enemy's body (F2.5).</summary>
    Enemy = 3,

    /// <summary>A corpse (F2.5).</summary>
    Corpse = 4,
}

/// <summary>What player projectiles can damage (F2.5); wired by the bootstrap. Either sim may be null.</summary>
public sealed class CombatTargets
{
    public Bulwark.Sim.Swarm.EnemySim? Enemies { get; set; }

    public Bulwark.Sim.Corpses.CorpseSim? Corpses { get; set; }

    /// <summary>Enemy structures (F5.3 Forward Hives). Null = none.</summary>
    public Bulwark.Sim.Combat.IHostileStructures? Structures { get; set; }

    public Bulwark.Sim.Combat.CombatRules Rules { get; set; } = Bulwark.Sim.Combat.CombatRules.Default;

    /// <summary>Mechs and other aggro targets; Player-kind ones take explosion splash (F2.8). Null = none.</summary>
    public Bulwark.Sim.Combat.AggroTargets? Aggro { get; set; }

    /// <summary>Who fired (players now; emplacements/squads later).</summary>
    public Bulwark.Sim.Combat.CombatantKind Attacker { get; set; } = Bulwark.Sim.Combat.CombatantKind.Player;
}

/// <summary>Published when a projectile hits the world. Presentation spawns hit VFX from it.</summary>
public readonly record struct ProjectileImpact(
    Vector3 Position, Vector3 Normal, ImpactSurface Surface, byte VisualId, int OwnerId, float Damage, byte DamageType);

/// <summary>
/// Steps a projectile pool at the fixed 30 Hz sim rate (ARCHITECTURE §6): kinematic integration,
/// swept-segment collision against the heightfield and (for player projectiles) static props, impact
/// events, expiry. Pure C# apart from the injected <see cref="IStaticRaycaster"/>. Allocation-free per tick.
/// </summary>
public sealed class ProjectileSystem : ISimTickable
{
    /// <summary>Clock order: after commands (−1000) and weapons (+50).</summary>
    public const int TickOrder = 100;

    public const float DefaultGravity = 9.81f;

    private readonly EventBus? _events;
    private readonly SimWorld _world;
    private readonly TargetRegistry? _targets;

    public ProjectileSystem(ProjectilePool pool, SimWorld world, EventBus? events, bool collideWithStatics = true,
        float gravity = DefaultGravity, TargetRegistry? targets = null)
    {
        _targets = targets;
        Pool = pool ?? throw new ArgumentNullException(nameof(pool));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _events = events;
        CollideWithStatics = collideWithStatics;
        Gravity = gravity;
    }

    public ProjectilePool Pool { get; }

    /// <summary>Enemies and corpses this system's projectiles hit and damage (F2.5).</summary>
    public CombatTargets? Combat { get; set; }

    public long EnemyHits { get; private set; }

    public long CorpseHits { get; private set; }

    /// <summary>Direct hits on enemy structures (F5.3).</summary>
    public long StructureHits { get; private set; }

    /// <summary>Explosion splash hits on mechs (F2.8).</summary>
    public long MechSplashHits { get; private set; }

    private readonly int[] _splash = new int[256];

    /// <summary>Raycast static props (player projectiles only; enemy projectiles use a coarse grid, F2.7).</summary>
    public bool CollideWithStatics { get; }

    public float Gravity { get; }

    public long TotalImpacts { get; private set; }

    public int ImpactsLastTick { get; private set; }

    public double LastTickMs { get; private set; }

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        long start = Stopwatch.GetTimestamp();
        var pool = Pool;
        var hf = _world.HeightField;
        var statics = CollideWithStatics ? _world.Statics : null;
        int impacts = 0;

        // Backwards: Free swap-removes the last active entry into index i, which was already processed.
        for (int i = pool.Count - 1; i >= 0; i--)
        {
            int s = pool.ActiveSlot(i);
            float step = pool.FirstStep[s] > 0f ? MathF.Min(pool.FirstStep[s], dt) : dt;
            pool.FirstStep[s] = 0f;
            var from = pool.Position[s];
            var vel = pool.Velocity[s];

            // Homing: steer toward the target's intercept point at no more than TurnRate.
            bool homing = false;
            LockCandidate target = default;
            int homingId = pool.HomingTargetId[s];
            if (homingId != 0 && _targets is not null && _targets.TryGetById(homingId, out target))
            {
                homing = true;
                float speed = vel.Length();
                if (speed > 1e-4f)
                {
                    var aim = Ballistics.InterceptPoint(from, target.Position, target.Velocity, speed);
                    var desired = aim - from;
                    if (desired.LengthSquared() > 1e-6f)
                        vel = Ballistics.RotateToward(vel / speed, desired.Normalized(), pool.TurnRate[s] * step) * speed;
                }
            }

            vel.Y -= Gravity * pool.GravityFactor[s] * step;
            var to = from + vel * step;
            pool.PrevPosition[s] = from;
            pool.Position[s] = to;
            pool.Velocity[s] = vel;
            pool.TimeLeft[s] -= step;

            float bestT = float.MaxValue;
            Vector3 hitPoint = default, hitNormal = default;
            var surface = ImpactSurface.Terrain;

            if (hf is not null && hf.IntersectSegment(from, to, out float tt))
            {
                bestT = tt;
                hitPoint = from + (to - from) * tt;
                hitNormal = hf.Normal(hitPoint.X, hitPoint.Z);
            }
            if (statics is not null && statics.Raycast(from, to, out var sp, out var sn))
            {
                float len2 = (to - from).LengthSquared();
                float st = len2 > 0f ? (sp - from).Dot(to - from) / len2 : 0f;
                if (st < bestT)
                {
                    bestT = st;
                    hitPoint = sp;
                    hitNormal = sn;
                    surface = ImpactSurface.Static;
                }
            }

            // Bodies: swarm enemies and corpses (spatial hashes).
            var combat = Combat;
            int hitEnemy = -1, hitCorpse = -1, hitStructure = -1;
            if (combat?.Enemies is { } enemies && enemies.RaycastEnemies(from, to, out int es, out float et) && et < bestT)
            {
                bestT = et;
                hitEnemy = es;
                hitPoint = from + (to - from) * et;
                var n = hitPoint - enemies.Position[es];
                hitNormal = n.LengthSquared() > 1e-6f ? n.Normalized() : -vel.Normalized();
                surface = ImpactSurface.Enemy;
            }
            if (combat?.Corpses is { } corpses && corpses.RaycastCorpses(from, to, out int cs, out float ct2) && ct2 < bestT)
            {
                bestT = ct2;
                hitCorpse = cs;
                hitEnemy = -1;
                hitPoint = from + (to - from) * ct2;
                var n = hitPoint - corpses.Position[cs];
                hitNormal = n.LengthSquared() > 1e-6f ? n.Normalized() : -vel.Normalized();
                surface = ImpactSurface.Corpse;
            }
            if (combat?.Structures is { } structures)
            {
                for (int k = 0; k < structures.StructureCount; k++)
                {
                    if (!structures.StructureAlive(k)) continue;
                    var c = structures.StructureCentre(k);
                    if (!Bulwark.Sim.Combat.StructureGeometry.SegmentSphere(from, to, c, structures.StructureRadius(k), out float sth) || sth >= bestT) continue;
                    bestT = sth;
                    hitStructure = k;
                    hitEnemy = hitCorpse = -1;
                    hitPoint = from + (to - from) * sth;
                    var n = hitPoint - c;
                    hitNormal = n.LengthSquared() > 1e-6f ? n.Normalized() : -vel.Normalized();
                    surface = ImpactSurface.Target;
                }
            }

            // Proximity fuse on the homing target (only if it comes before any world hit).
            if (homing)
            {
                var seg = to - from;
                float len2 = seg.LengthSquared();
                float ct = len2 > 0f ? Math.Clamp((target.Position - from).Dot(seg) / len2, 0f, 1f) : 0f;
                var closest = from + seg * ct;
                float fuse = pool.ProximityRadius[s] + target.Radius;
                if (ct < bestT && closest.DistanceSquaredTo(target.Position) <= fuse * fuse)
                {
                    bestT = ct;
                    hitCorpse = -1;
                    hitEnemy = combat?.Enemies is { } en && homingId is > 0 and < 65536 ? en.SlotOf((ushort)homingId) : -1;
                    hitStructure = combat?.Structures?.StructureOfTargetId(homingId) ?? -1;
                    hitPoint = closest;
                    var away = closest - target.Position;
                    hitNormal = away.LengthSquared() > 1e-6f ? away.Normalized() : -vel.Normalized();
                    surface = hitEnemy >= 0 ? ImpactSurface.Enemy : ImpactSurface.Target;
                }
            }

            if (bestT <= 1f)
            {
                if (combat is not null) ApplyHit(combat, s, hitEnemy, hitCorpse, hitStructure, hitPoint, vel);
                _events?.Publish(new ProjectileImpact(hitPoint, hitNormal, surface, pool.VisualId[s], pool.OwnerId[s], pool.Damage[s], pool.DamageType[s]));
                pool.Free(s);
                impacts++;
            }
            else if (pool.TimeLeft[s] <= 0f)
            {
                pool.Free(s);
            }
        }

        ImpactsLastTick = impacts;
        TotalImpacts += impacts;
        LastTickMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>
    /// Direct damage to the body hit, then splash around the impact (F2.5). All numbers come from
    /// <see cref="Bulwark.Sim.Combat.DamageResolver"/>; splash is kinetic with linear falloff and skips the
    /// direct victim.
    /// </summary>
    private void ApplyHit(CombatTargets combat, int s, int hitEnemy, int hitCorpse, int hitStructure, Vector3 point, Vector3 vel)
    {
        var pool = Pool;
        float speed = vel.Length();
        var dir = speed > 1e-4f ? vel / speed : Vector3.Forward;
        var rules = combat.Rules;
        var type = (Bulwark.Mech.DamageType)pool.DamageType[s];
        int owner = pool.OwnerId[s];
        var enemies = combat.Enemies;
        var corpses = combat.Corpses;
        var attacker = pool.Attacker[s];
        int directEnemyNetId = -1;

        if (hitEnemy >= 0 && enemies is not null && enemies.IsAlive(hitEnemy))
        {
            directEnemyNetId = enemies.NetId[hitEnemy];
            var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Enemy, pool.Damage[s], type, pool.Impulse[s], enemies, hitEnemy, rules);
            enemies.ApplyDamage(hitEnemy, r.Damage, r.Impulse, dir, owner);
            EnemyHits++;
        }
        else if (hitCorpse >= 0 && corpses is not null && corpses.IsAlive(hitCorpse))
        {
            var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Corpse, pool.Damage[s], type, pool.Impulse[s], null, 0, rules);
            corpses.ApplyDamage(hitCorpse, r.Damage, r.Impulse, dir);
            CorpseHits++;
            hitCorpse = corpses.IsAlive(hitCorpse) ? hitCorpse : -2; // gibbed: skip in splash
        }

        var structs = combat.Structures;
        if (hitStructure >= 0 && structs is not null && structs.StructureAlive(hitStructure))
        {
            // F5.3: an enemy structure (Forward Hive) is an Enemy-side victim with no armour.
            var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Enemy, pool.Damage[s], type, 0f, null, 0, rules);
            structs.DamageStructure(hitStructure, r.Damage, owner);
            StructureHits++;
        }

        float radius = pool.SplashRadius[s];
        if (radius <= 0f) return;
        float splashDamage = pool.Damage[s];
        float splashImpulse = pool.Impulse[s];
        if (structs is not null)
        {
            for (int k = 0; k < structs.StructureCount; k++)
            {
                if (k == hitStructure || !structs.StructureAlive(k)) continue;
                float d = MathF.Max(0f, point.DistanceTo(structs.StructureCentre(k)) - structs.StructureRadius(k));
                float f = Bulwark.Sim.Combat.DamageResolver.SplashFraction(d, radius, rules);
                if (f <= 0f || d > radius) continue;
                var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Enemy, splashDamage * f, Bulwark.Mech.DamageType.Kinetic, 0f, null, 0, rules);
                structs.DamageStructure(k, r.Damage, owner);
            }
        }
        if (enemies is not null)
        {
            int n = enemies.EnemiesInRadius(point, radius, _splash);
            for (int k = 0; k < n; k++)
            {
                int e = _splash[k];
                if (!enemies.IsAlive(e) || enemies.NetId[e] == directEnemyNetId) continue;
                var away = enemies.Position[e] - point;
                float d = away.Length();
                float f = Bulwark.Sim.Combat.DamageResolver.SplashFraction(d, radius, rules);
                if (f <= 0f) continue;
                var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Enemy, splashDamage * f, Bulwark.Mech.DamageType.Kinetic, splashImpulse * f, enemies, e, rules);
                enemies.ApplyDamage(e, r.Damage, r.Impulse, d > 1e-4f ? away / d : Vector3.Up, owner);
            }
        }
        if (combat.Aggro is { } aggro)
        {
            // Explosion splash also hits mechs, the shooter's own included (F2.8; GDD §3.6 player → player 25%,
            // full impulse), and NPC squad members (F4.5). Direct hits on them stay off: bullets pass through.
            for (int k = 0; k < aggro.Count; k++)
            {
                var target = aggro[k];
                // Mechs and (F4.5) NPC squad members: player → NPC ally 25 %, NPC → anyone friendly 0 (impulse only).
                if (!target.IsAlive || target.CombatKind is not (Bulwark.Sim.Combat.CombatantKind.Player or Bulwark.Sim.Combat.CombatantKind.NpcAlly)) continue;
                float d = EnemyProjectiles.DistanceToCylinder(point, target.FeetPosition, target.BodyRadius, target.BodyHeight);
                if (d > radius) continue;
                float f = Bulwark.Sim.Combat.DamageResolver.SplashFraction(d, radius, rules);
                if (f <= 0f) continue;
                var e = new Bulwark.Sim.Combat.DamageEvent
                {
                    Attacker = attacker,
                    Victim = target.CombatKind,
                    Damage = splashDamage * f,
                    Type = Bulwark.Mech.DamageType.Kinetic,
                    KineticArmour = target.KineticArmour,
                    EnergyArmour = target.EnergyArmour,
                    Impulse = splashImpulse * f,
                };
                var r = Bulwark.Sim.Combat.DamageResolver.Resolve(in e, rules);
                var away = target.FeetPosition - point;
                away.Y = 0f;
                target.ApplyDamage(in r, point, away.LengthSquared() > 1e-6f ? away.Normalized() : dir, owner);
                MechSplashHits++;
            }
        }
        if (corpses is not null)
        {
            int n = corpses.CorpsesInRadius(point, radius, _splash);
            for (int k = 0; k < n; k++)
            {
                int c = _splash[k];
                if (c == hitCorpse || !corpses.IsAlive(c)) continue;
                var away = corpses.Position[c] - point;
                float d = away.Length();
                float f = Bulwark.Sim.Combat.DamageResolver.SplashFraction(d, radius, rules);
                if (f <= 0f) continue;
                var r = Resolve(combat, attacker, Bulwark.Sim.Combat.CombatantKind.Corpse, splashDamage * f, Bulwark.Mech.DamageType.Kinetic, splashImpulse * f, null, 0, rules);
                corpses.ApplyDamage(c, r.Damage, r.Impulse, d > 1e-4f ? away / d : Vector3.Up);
            }
        }
    }

    private static Bulwark.Sim.Combat.DamageResult Resolve(CombatTargets combat, Bulwark.Sim.Combat.CombatantKind attacker, Bulwark.Sim.Combat.CombatantKind victim, float damage,
        Bulwark.Mech.DamageType type, float impulse, Bulwark.Sim.Swarm.EnemySim? enemies, int slot, in Bulwark.Sim.Combat.CombatRules rules)
    {
        var e = new Bulwark.Sim.Combat.DamageEvent
        {
            Attacker = attacker,
            Victim = victim,
            Damage = damage,
            Type = type,
            Impulse = impulse,
        };
        if (enemies is not null)
        {
            ref readonly var stats = ref enemies.Types[enemies.TypeId[slot]];
            e.KineticArmour = stats.KineticArmour;
            e.EnergyArmour = stats.EnergyArmour;
        }
        return Bulwark.Sim.Combat.DamageResolver.Resolve(in e, in rules);
    }
}
