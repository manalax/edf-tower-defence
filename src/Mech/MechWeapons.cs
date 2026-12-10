namespace Bulwark.Mech;

using System;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>Per-tick firing input for a mech's weapons (host side, from the validated intent + body pose).</summary>
public struct WeaponFireInput
{
    public bool FireRight;
    public bool FireLeft;

    /// <summary>World point the pilot's crosshair is on (client raycast).</summary>
    public Vector3 AimPoint;

    /// <summary>Unit aim direction from aim yaw/pitch (fallback when the aim point is unusable).</summary>
    public Vector3 AimForward;

    public Vector3 RightMuzzle;
    public Vector3 LeftMuzzle;

    /// <summary>FCS soft-lock: when set, arm weapons lead this target instead of using <see cref="AimPoint"/>.</summary>
    public bool HasLockTarget;
    public Vector3 LockTargetPosition;
    public Vector3 LockTargetVelocity;
}

/// <summary>
/// Host-side fire control for a mech's arm weapons (F1.5): holds each slot's fire-rate timer and spawns
/// projectiles into the pool while its trigger is held. Shots happen at exact sub-tick times, so a
/// weapon's rate of fire is accurate whatever its relation to the 30 Hz tick. The first shot fires on
/// the press; the timer keeps running while released, so tapping can't beat the rate of fire.
/// Magazines/reload/energy weapons arrive in F1.7; shoulder weapons in F1.6/F1.7.
/// </summary>
public sealed class MechWeapons
{
    /// <summary>Aim points closer than this to the muzzle aren't used (would fire sideways).</summary>
    public const float MinConvergenceDistance = 3f;

    /// <summary>Float slack at the tick boundary: a shot due exactly at the end of a tick belongs to the next one.</summary>
    private const float BoundaryEpsilon = 1e-5f;

    private readonly WeaponStats? _right;
    private readonly WeaponStats? _left;
    private float _rightTimer;
    private float _leftTimer;

    public MechWeapons(WeaponStats? rightArm, WeaponStats? leftArm)
    {
        _right = rightArm is { RoundsPerMinute: > 0f } ? rightArm : null;
        _left = leftArm is { RoundsPerMinute: > 0f } ? leftArm : null;
    }

    public long ShotsFired { get; private set; }

    /// <summary>Fires whatever is due this tick into <paramref name="pool"/>.</summary>
    /// <returns>Shots spawned this tick.</returns>
    public int Step(in WeaponFireInput input, float dt, ProjectilePool pool, int ownerId)
    {
        int shots = 0;
        if (_right is { } r) shots += StepSlot(r, ref _rightTimer, input.FireRight, input.RightMuzzle, input, dt, pool, ownerId);
        if (_left is { } l) shots += StepSlot(l, ref _leftTimer, input.FireLeft, input.LeftMuzzle, input, dt, pool, ownerId);
        ShotsFired += shots;
        return shots;
    }

    private static int StepSlot(in WeaponStats weapon, ref float timer, bool held, Vector3 muzzle,
        in WeaponFireInput input, float dt, ProjectilePool pool, int ownerId)
    {
        if (!held)
        {
            timer = MathF.Max(0f, timer - dt);
            return 0;
        }

        float interval = 60f / weapon.RoundsPerMinute;
        var aimPoint = input.HasLockTarget
            ? MechFcs.InterceptPoint(muzzle, input.LockTargetPosition, input.LockTargetVelocity, weapon.ProjectileSpeed)
            : input.AimPoint;
        var dir = AimDirection(muzzle, aimPoint, input.AimForward);
        var spawn = new ProjectileSpawn
        {
            Position = muzzle,
            Velocity = dir * weapon.ProjectileSpeed,
            GravityFactor = weapon.GravityFactor,
            Lifetime = weapon.Range / weapon.ProjectileSpeed,
            Damage = weapon.Damage,
            DamageType = (byte)weapon.DamageType,
            VisualId = weapon.VisualId,
            OwnerId = ownerId,
        };

        int shots = 0;
        float t = MathF.Max(0f, timer);
        while (t < dt - BoundaryEpsilon)
        {
            spawn.FirstStep = dt - t; // flies only for the rest of this tick
            if (pool.Spawn(spawn) >= 0) shots++;
            t += interval;
        }
        timer = t - dt;
        return shots;
    }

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
}
