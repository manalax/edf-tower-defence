namespace Bulwark.Mech;

using System;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>Weapon mount points (GDD §3.1).</summary>
public enum WeaponSlot
{
    RightArm = 0,
    LeftArm = 1,
    Shoulder = 2,
}

/// <summary>Per-tick firing input for a mech's weapons (host side, from the validated intent + body pose).</summary>
public struct WeaponFireInput
{
    public bool FireRight;
    public bool FireLeft;

    /// <summary>Shoulder trigger pressed (edge): launches a salvo.</summary>
    public bool FireShoulder;

    /// <summary>Manual reload pressed (edge).</summary>
    public bool Reload;

    /// <summary>World point the pilot's crosshair is on (client raycast).</summary>
    public Vector3 AimPoint;

    /// <summary>Unit aim direction from aim yaw/pitch (fallback when the aim point is unusable).</summary>
    public Vector3 AimForward;

    public Vector3 RightMuzzle;
    public Vector3 LeftMuzzle;
    public Vector3 ShoulderMuzzle;

    /// <summary>FCS soft-lock: when set, arm weapons lead this target instead of using <see cref="AimPoint"/>.</summary>
    public bool HasLockTarget;
    public Vector3 LockTargetPosition;
    public Vector3 LockTargetVelocity;
}

/// <summary>
/// Host-side fire control for a mech's three weapon slots (F1.5 rate of fire, F1.7 weapons pass 1):
/// <list type="bullet">
/// <item><b>Rate of fire</b> with exact sub-tick shot timing; the first shot fires on the press and tapping
/// can't beat the rate.</item>
/// <item><b>Magazines</b> with infinite reserve (GDD §3.5): empty → automatic reload; manual reload of any
/// non-full magazine; no firing while reloading.</item>
/// <item><b>Energy weapons</b>: every shot pays <c>EnergyPerShot</c> through <see cref="MechEnergy.TryBurst"/>, so
/// they stop at redline.</item>
/// <item><b>Spread</b>: random cone per shot from a seeded per-mech RNG (host-authoritative, reproducible).</item>
/// <item><b>Shoulder salvo</b>: a press launches one homing missile per FCS lock (consuming the locks), one per
/// <c>SalvoInterval</c>, fanned out at launch; with no locks, one unguided missile at the crosshair.</item>
/// </list>
/// Pure and allocation-free per tick.
/// </summary>
public sealed class MechWeapons
{
    /// <summary>Aim points closer than this to the muzzle aren't used (would fire sideways).</summary>
    public const float MinConvergenceDistance = 3f;

    /// <summary>Missile proximity fuse around its target, m (plus the target's radius).</summary>
    public const float MissileProximity = 1.5f;

    public const int MaxSalvo = 32;

    /// <summary>Float slack at the tick boundary: a shot due exactly at the end of a tick belongs to the next one.</summary>
    private const float BoundaryEpsilon = 1e-5f;

    private readonly WeaponStats?[] _weapons = new WeaponStats?[3];
    private readonly int[] _ammo = new int[3];
    private readonly float[] _reloadLeft = new float[3];
    private readonly float[] _timer = new float[3];
    private readonly int[] _salvoTargets = new int[MaxSalvo];
    private int _salvoCount;
    private int _salvoIndex;
    private float _salvoTimer;
    private uint _rng;

    public MechWeapons(WeaponStats? rightArm, WeaponStats? leftArm, WeaponStats? shoulder = null, uint seed = 0x9E3779B9u)
    {
        _weapons[0] = Usable(rightArm);
        _weapons[1] = Usable(leftArm);
        _weapons[2] = Usable(shoulder);
        for (int i = 0; i < 3; i++) _ammo[i] = _weapons[i]?.MagazineSize ?? 0;
        _rng = seed == 0 ? 1u : seed;
    }

    private static WeaponStats? Usable(WeaponStats? w) => w is { RoundsPerMinute: > 0f, ProjectileSpeed: > 0f } ? w : null;

    public long ShotsFired { get; private set; }

    public WeaponStats? Weapon(WeaponSlot slot) => _weapons[(int)slot];

    /// <summary>Rounds left in the magazine (energy-only weapons: 0).</summary>
    public int Ammo(WeaponSlot slot) => _ammo[(int)slot];

    public int MagazineSize(WeaponSlot slot) => _weapons[(int)slot]?.MagazineSize ?? 0;

    public bool IsReloading(WeaponSlot slot) => _reloadLeft[(int)slot] > 0f;

    /// <summary>0 = reload just started … 1 = ready (also 1 when not reloading).</summary>
    public float ReloadProgress(WeaponSlot slot)
    {
        int i = (int)slot;
        if (_reloadLeft[i] <= 0f || _weapons[i] is not { ReloadSeconds: > 0f } w) return 1f;
        return 1f - _reloadLeft[i] / w.ReloadSeconds;
    }

    /// <summary>Missiles of the current salvo still to launch.</summary>
    public int SalvoRemaining => _salvoCount - _salvoIndex;

    /// <summary>Fires whatever is due this tick into <paramref name="pool"/>.</summary>
    /// <param name="fcs">Supplies (and has consumed) multi-locks for the shoulder salvo; may be null.</param>
    /// <returns>Projectiles spawned this tick.</returns>
    public int Step(in WeaponFireInput input, float dt, ProjectilePool pool, int ownerId,
        ref MechEnergy energy, in MechEnergyStats energyStats, MechFcs? fcs = null)
    {
        for (int i = 0; i < 3; i++) AdvanceReload(i, dt);
        if (input.Reload) StartManualReloads();

        int shots = 0;
        shots += StepArm(0, input.FireRight, input.RightMuzzle, input, dt, pool, ownerId, ref energy, energyStats);
        shots += StepArm(1, input.FireLeft, input.LeftMuzzle, input, dt, pool, ownerId, ref energy, energyStats);
        shots += StepShoulder(input, dt, pool, ownerId, ref energy, energyStats, fcs);
        ShotsFired += shots;
        return shots;
    }

    /// <summary>Convenience overload with unlimited energy (tests, tools).</summary>
    public int Step(in WeaponFireInput input, float dt, ProjectilePool pool, int ownerId)
    {
        var energy = MechEnergy.Full(MechEnergyStats.Default);
        return Step(input, dt, pool, ownerId, ref energy, MechEnergyStats.Default);
    }

    private void AdvanceReload(int i, float dt)
    {
        if (_reloadLeft[i] <= 0f) return;
        _reloadLeft[i] -= dt;
        if (_reloadLeft[i] <= 0f)
        {
            _reloadLeft[i] = 0f;
            _ammo[i] = _weapons[i]!.Value.MagazineSize;
        }
    }

    private void StartReload(int i)
    {
        if (_weapons[i] is not { MagazineSize: > 0 } w || _reloadLeft[i] > 0f) return;
        if (w.ReloadSeconds <= 0f)
        {
            _ammo[i] = w.MagazineSize;
            return;
        }
        _reloadLeft[i] = w.ReloadSeconds;
    }

    private void StartManualReloads()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_weapons[i] is not { MagazineSize: > 0 } w || _ammo[i] >= w.MagazineSize) continue;
            if (i == 2 && SalvoRemaining > 0) continue;
            StartReload(i);
        }
    }

    /// <summary>Takes one round's cost (magazine and/or energy). False if the weapon can't fire now.</summary>
    private bool TryPayShot(int i, in WeaponStats w, ref MechEnergy energy, in MechEnergyStats energyStats)
    {
        bool usesMagazine = w.MagazineSize > 0;
        if (usesMagazine && _ammo[i] <= 0)
        {
            StartReload(i);
            return false;
        }
        if (w.EnergyPerShot > 0f && !energy.TryBurst(w.EnergyPerShot, energyStats)) return false;
        if (usesMagazine) _ammo[i]--;
        return true;
    }

    private int StepArm(int i, bool held, Vector3 muzzle, in WeaponFireInput input, float dt,
        ProjectilePool pool, int ownerId, ref MechEnergy energy, in MechEnergyStats energyStats)
    {
        if (_weapons[i] is not { } weapon) return 0;
        if (!held || _reloadLeft[i] > 0f)
        {
            _timer[i] = MathF.Max(0f, _timer[i] - dt);
            return 0;
        }

        float interval = 60f / weapon.RoundsPerMinute;
        var aimPoint = input.HasLockTarget
            ? Ballistics.InterceptPoint(muzzle, input.LockTargetPosition, input.LockTargetVelocity, weapon.ProjectileSpeed)
            : input.AimPoint;
        var baseDir = AimDirection(muzzle, aimPoint, input.AimForward);
        var spawn = BaseSpawn(weapon, muzzle, ownerId);

        int shots = 0;
        float t = MathF.Max(0f, _timer[i]);
        while (t < dt - BoundaryEpsilon)
        {
            if (!TryPayShot(i, weapon, ref energy, energyStats)) break;
            spawn.Velocity = RandomInCone(baseDir, weapon.Spread) * weapon.ProjectileSpeed;
            spawn.FirstStep = dt - t; // flies only for the rest of this tick
            if (pool.Spawn(spawn) >= 0) shots++;
            t += interval;
            if (weapon.MagazineSize > 0 && _ammo[i] == 0)
            {
                StartReload(i);
                break;
            }
        }
        _timer[i] = t - dt;
        return shots;
    }

    private int StepShoulder(in WeaponFireInput input, float dt, ProjectilePool pool, int ownerId,
        ref MechEnergy energy, in MechEnergyStats energyStats, MechFcs? fcs)
    {
        if (_weapons[2] is not { } weapon) return 0;

        if (input.FireShoulder && SalvoRemaining == 0 && _reloadLeft[2] <= 0f)
            BeginSalvo(weapon, fcs);
        if (SalvoRemaining == 0) return 0;

        float interval = MathF.Max(weapon.SalvoInterval, 1e-3f);
        var unguidedDir = AimDirection(input.ShoulderMuzzle, input.AimPoint, input.AimForward);
        var right = input.AimForward.Cross(Vector3.Up);
        right = right.LengthSquared() > 1e-6f ? right.Normalized() : Vector3.Right;
        var up = right.Cross(input.AimForward).Normalized();
        var spawn = BaseSpawn(weapon, input.ShoulderMuzzle, ownerId);

        int shots = 0;
        float t = MathF.Max(0f, _salvoTimer);
        while (t < dt - BoundaryEpsilon && SalvoRemaining > 0)
        {
            if (!TryPayShot(2, weapon, ref energy, energyStats))
            {
                _salvoCount = _salvoIndex; // out of ammo/energy: the rest of the salvo is lost
                break;
            }
            int target = _salvoTargets[_salvoIndex];
            Vector3 dir;
            if (target != 0)
            {
                // Launch up and fanned out; homing takes it from there.
                float phi = _salvoIndex * 2.39996f; // golden angle: even spread for any salvo size
                var fan = (right * MathF.Cos(phi) + up * MathF.Sin(phi)) * MathF.Tan(weapon.LaunchSpread);
                dir = (input.AimForward + up * 0.35f + fan).Normalized();
                spawn.HomingTargetId = target;
                spawn.TurnRate = weapon.HomingTurnRate;
                spawn.ProximityRadius = MissileProximity;
            }
            else
            {
                dir = RandomInCone(unguidedDir, weapon.Spread);
                spawn.HomingTargetId = 0;
                spawn.TurnRate = 0f;
                spawn.ProximityRadius = 0f;
            }
            spawn.Velocity = dir * weapon.ProjectileSpeed;
            spawn.FirstStep = dt - t;
            if (pool.Spawn(spawn) >= 0) shots++;
            _salvoIndex++;
            t += interval;
        }
        _salvoTimer = t - dt;
        if (SalvoRemaining == 0)
        {
            _salvoCount = _salvoIndex = 0;
            _salvoTimer = 0f;
            if (weapon.MagazineSize > 0 && _ammo[2] == 0) StartReload(2);
        }
        return shots;
    }

    /// <summary>One missile per lock (interleaving targets), limited by ammo; no locks → one unguided.</summary>
    private void BeginSalvo(in WeaponStats weapon, MechFcs? fcs)
    {
        int available = weapon.MagazineSize > 0 ? _ammo[2] : MaxSalvo;
        if (available <= 0)
        {
            StartReload(2);
            return;
        }

        int n = 0;
        if (fcs is not null && fcs.TotalLocks > 0)
        {
            for (int round = 0; n < available && n < MaxSalvo; round++)
            {
                bool any = false;
                for (int slot = 0; slot < fcs.LockSlotCount && n < available && n < MaxSalvo; slot++)
                {
                    if (fcs.LockSlotLocks(slot) <= round) continue;
                    _salvoTargets[n++] = fcs.LockSlotTarget(slot);
                    any = true;
                }
                if (!any) break;
            }
            fcs.ClearLocks();
        }
        if (n == 0) _salvoTargets[n++] = 0; // dumb-fire one
        _salvoCount = n;
        _salvoIndex = 0;
        _salvoTimer = 0f;
    }

    private static ProjectileSpawn BaseSpawn(in WeaponStats weapon, Vector3 muzzle, int ownerId) => new()
    {
        Position = muzzle,
        GravityFactor = weapon.GravityFactor,
        Lifetime = weapon.Range / weapon.ProjectileSpeed,
        Damage = weapon.Damage,
        Impulse = weapon.Impulse,
        SplashRadius = weapon.SplashRadius,
        DamageType = (byte)weapon.DamageType,
        VisualId = weapon.VisualId,
        OwnerId = ownerId,
    };

    /// <summary>Muzzle→aim point, unless the point is too close or behind the aim direction.</summary>
    public static Vector3 AimDirection(Vector3 muzzle, Vector3 aimPoint, Vector3 aimForward)
    {
        var toPoint = aimPoint - muzzle;
        float dist = toPoint.Length();
        if (dist >= MinConvergenceDistance)
        {
            var dir = toPoint / dist;
            if (dir.Dot(aimForward) > 0.2f) return dir;
        }
        return aimForward;
    }

    /// <summary>Uniform random direction within <paramref name="halfAngle"/> of unit <paramref name="dir"/>.</summary>
    public Vector3 RandomInCone(Vector3 dir, float halfAngle)
    {
        if (halfAngle <= 0f) return dir;
        float cosMax = MathF.Cos(halfAngle);
        float cosTheta = 1f - NextFloat() * (1f - cosMax);
        float sinTheta = MathF.Sqrt(MathF.Max(0f, 1f - cosTheta * cosTheta));
        float phi = NextFloat() * MathF.Tau;
        var a = MathF.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Right;
        var u = dir.Cross(a).Normalized();
        var v = dir.Cross(u);
        return (dir * cosTheta + (u * MathF.Cos(phi) + v * MathF.Sin(phi)) * sinTheta).Normalized();
    }

    /// <summary>xorshift32 in [0, 1).</summary>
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
