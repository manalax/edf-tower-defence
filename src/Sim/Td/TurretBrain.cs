namespace Bulwark.Sim.Td;

using System;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>Weapon numbers a <see cref="TurretBrain"/> fires with (one tier of a turret).</summary>
public readonly record struct TurretParams
{
    public float Range { get; init; }
    public float FireInterval { get; init; }
    public float Damage { get; init; }
    public float ProjectileSpeed { get; init; }
    public float Spread { get; init; }
    public float Impulse { get; init; }
    public float RetargetInterval { get; init; }

    /// <summary>rad/s.</summary>
    public float TurnRate { get; init; }

    /// <summary>Projectile owner id (kill credit).</summary>
    public int OwnerId { get; init; }
}

/// <summary>
/// Shared auto-turret logic (F3.1 FOB turret, F3.4 emplacements): every <c>RetargetInterval</c> pick the in-range
/// enemy closest to a reference point (the FOB: the most advanced threat), slew at the turn rate, lead the shot
/// and fire into the player projectile pool when within <see cref="FireCone"/>. Allocation-free per tick.
/// </summary>
public sealed class TurretBrain
{
    /// <summary>Fires when the aim is within this of the lead point, rad.</summary>
    public const float FireCone = 4f * MathF.PI / 180f;

    private readonly int[] _inRange = new int[512];
    private uint _rng;
    private float _fireCooldown;
    private float _retargetIn;

    public TurretBrain(uint seed = 0x9E3779B9u) => _rng = seed == 0 ? 1u : seed;

    /// <summary>Optional line-of-sight test (muzzle, target) → visible.</summary>
    public Func<Vector3, Vector3, bool>? CanSee { get; set; }

    /// <summary>How far along the shot direction rounds start (clear of the turret's own structure).</summary>
    public Func<Vector3, float>? MuzzleClearance { get; set; }

    /// <summary>rad, yaw about +Y from −Z.</summary>
    public float Yaw { get; set; }

    /// <summary>rad, up positive.</summary>
    public float Pitch { get; set; }

    public int TargetNetId { get; private set; }

    public long Shots { get; private set; }

    public void Reset()
    {
        TargetNetId = 0;
        Shots = 0;
        _fireCooldown = 0f;
        _retargetIn = 0f;
    }

    /// <summary>One sim step. <paramref name="reference"/> = the point targets are ranked by (closest first).</summary>
    public void Step(float dt, EnemySim enemies, ProjectilePool pool, in TurretParams p, Vector3 muzzle, Vector3 reference)
    {
        _retargetIn -= dt;
        _fireCooldown = MathF.Max(0f, _fireCooldown - dt);
        int slot = TargetNetId != 0 ? enemies.SlotOf((ushort)TargetNetId) : -1;
        if (slot >= 0 && Horizontal(enemies.Position[slot], muzzle) > p.Range) slot = -1;
        if (_retargetIn <= 0f || slot < 0)
        {
            _retargetIn = p.RetargetInterval;
            slot = Pick(enemies, muzzle, reference, p.Range);
            TargetNetId = slot >= 0 ? enemies.NetId[slot] : 0;
        }
        if (slot < 0) return;

        var aimPoint = Ballistics.InterceptPoint(muzzle, enemies.Position[slot], enemies.Velocity[slot], p.ProjectileSpeed);
        var to = aimPoint - muzzle;
        float wantYaw = MathF.Atan2(-to.X, -to.Z);
        float wantPitch = MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z));
        float step = p.TurnRate * dt;
        Yaw = Mathf.Wrap(Yaw + Math.Clamp(AngleDelta(Yaw, wantYaw), -step, step), -MathF.PI, MathF.PI);
        Pitch += Math.Clamp(wantPitch - Pitch, -step, step);
        bool aligned = MathF.Abs(AngleDelta(Yaw, wantYaw)) < FireCone && MathF.Abs(wantPitch - Pitch) < FireCone;
        if (!aligned || _fireCooldown > 0f) return;

        _fireCooldown += p.FireInterval;
        var dir = Basis.FromEuler(new Vector3(Pitch, Yaw, 0f)) * Vector3.Forward;
        dir = SpreadDir(dir, p.Spread);
        float clear = MuzzleClearance?.Invoke(dir) ?? 1.2f;
        pool.Spawn(new ProjectileSpawn
        {
            Position = muzzle + dir * clear,
            Velocity = dir * p.ProjectileSpeed,
            Lifetime = p.Range * 1.5f / p.ProjectileSpeed,
            Damage = p.Damage,
            DamageType = (byte)Bulwark.Mech.DamageType.Kinetic,
            OwnerId = p.OwnerId,
            Impulse = p.Impulse,
            VisualId = 0,
        });
        Shots++;
    }

    private int Pick(EnemySim enemies, Vector3 muzzle, Vector3 reference, float range)
    {
        int n = enemies.EnemiesInRadius(muzzle, range, _inRange);
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            int s = _inRange[i];
            if (!enemies.IsAlive(s)) continue;
            var e = enemies.Position[s];
            if (CanSee is { } see && !see(muzzle, e)) continue;
            float dx = e.X - reference.X, dz = e.Z - reference.Z, d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best;
    }

    private Vector3 SpreadDir(Vector3 dir, float cone)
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

    private static float Horizontal(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}
