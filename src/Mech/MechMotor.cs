namespace Bulwark.Mech;

using System;
using Godot;

/// <summary>What the pilot wants this step. Produced from a validated <c>PlayerInputCommand</c>.</summary>
public struct MechIntent
{
    /// <summary>Move input relative to the aim direction: X = strafe right, Y = forward. Length ≤ 1.</summary>
    public Vector2 Move;

    /// <summary>Aim yaw (rad, Godot convention: +Y rotation turns left, yaw 0 faces −Z).</summary>
    public float AimYaw;

    /// <summary>Aim pitch (rad, + looks up).</summary>
    public float AimPitch;

    /// <summary>Jump pressed (edge, consumed once).</summary>
    public bool Jump;

    /// <summary>Jump held: fires the jump jets while airborne (lift, paid in energy).</summary>
    public bool JumpHeld;

    /// <summary>Boost held.</summary>
    public bool Boost;

    /// <summary>Quick-boost pressed (edge, consumed once).</summary>
    public bool QuickBoost;

    /// <summary>Right-arm trigger held.</summary>
    public bool FireRight;

    /// <summary>Left-arm trigger held.</summary>
    public bool FireLeft;

    /// <summary>World point under the pilot's crosshair.</summary>
    public Vector3 AimPoint;

    /// <summary>Lock-cycle pressed (edge, consumed once).</summary>
    public bool CycleLock;

    /// <summary>Shoulder trigger pressed (edge, consumed once).</summary>
    public bool FireShoulder;

    /// <summary>Reload pressed (edge, consumed once).</summary>
    public bool Reload;
}

/// <summary>Dynamic movement state owned by the host's mech.</summary>
public struct MechMotorState
{
    public Vector3 Velocity;
    public float BodyYaw;
    public float QuickBoostCooldownLeft;

    /// <summary>Hold-boost was active (and paid for) during the last step.</summary>
    public bool Boosting;

    /// <summary>The jump jets were firing (and paid for) during the last step.</summary>
    public bool Jetting;

    /// <summary>A quick-boost fired during the last step.</summary>
    public bool QuickBoosted;
}

/// <summary>
/// Pure movement model for a mech (GDD §3.1/§3.4): inertia, a body turn-rate cap, aim-relative
/// strafing (not tank controls), jump and gravity, plus boost (F1.2): hold-boost raises top speed (on the ground
/// and in the air), quick-boost dashes, and holding Jump in the air fires the jump jets for lift; all paid from
/// <see cref="MechEnergy"/>.
/// <see cref="MechController"/> feeds the result to CharacterBody3D.MoveAndSlide, then writes the
/// post-collision velocity back.
/// </summary>
public static class MechMotor
{
    /// <summary>Downward speed applied while grounded so the body stays snapped to slopes.</summary>
    public const float GroundStickSpeed = 1f;

    /// <summary>
    /// Steps movement with unlimited energy (no boost costs tracked). Convenience for callers that
    /// don't care about energy; behaviour without boost input is identical to the full overload.
    /// </summary>
    public static void Step(ref MechMotorState state, in MechIntent intent, in MechMovementStats stats, bool grounded, float dt)
    {
        var energy = MechEnergy.Full(MechEnergyStats.Default);
        Step(ref state, ref energy, intent, stats, MechEnergyStats.Default, grounded, dt);
    }

    /// <summary>
    /// Order: turn body → quick-boost (burst) → hold-boost and jump jets (drain; redline cancels them) →
    /// horizontal inertia → vertical (jump / gravity / jet lift) → energy regen.
    /// </summary>
    public static void Step(ref MechMotorState state, ref MechEnergy energy, in MechIntent intent,
        in MechMovementStats stats, in MechEnergyStats energyStats, bool grounded, float dt)
    {
        state.Boosting = false;
        state.Jetting = false;
        state.QuickBoosted = false;
        if (dt <= 0f) return;

        // Body yaw chases the aim at no more than TurnRate.
        float maxTurn = stats.TurnRate * dt;
        state.BodyYaw = WrapAngle(state.BodyYaw + Math.Clamp(AngleDelta(state.BodyYaw, intent.AimYaw), -maxTurn, maxTurn));

        // Aim-relative move direction in world XZ.
        var move = intent.Move;
        float len = move.Length();
        if (len > 1f) move /= len;
        float sin = MathF.Sin(intent.AimYaw), cos = MathF.Cos(intent.AimYaw);
        var forward = new Vector2(-sin, -cos);
        var right = new Vector2(cos, -sin);
        var moveWorld = right * move.X + forward * move.Y;
        bool hasInput = move.LengthSquared() > 1e-6f;

        var horizontal = new Vector2(state.Velocity.X, state.Velocity.Z);
        state.QuickBoostCooldownLeft = MathF.Max(0f, state.QuickBoostCooldownLeft - dt);

        // Quick-boost: instant dash, in the move direction or straight ahead.
        if (intent.QuickBoost && state.QuickBoostCooldownLeft <= 0f && energy.TryBurst(stats.QuickBoostCost, energyStats))
        {
            var dir = hasInput ? moveWorld.Normalized() : forward;
            horizontal = dir * stats.QuickBoostSpeed;
            state.QuickBoostCooldownLeft = stats.QuickBoostCooldown;
            state.QuickBoosted = true;
        }

        // Hold-boost: horizontal speed only, on the ground and in the air; costs energy only while moving.
        state.Boosting = intent.Boost && hasInput && energy.TryDrain(stats.BoostDrain * dt, energyStats);

        // Jump jets: hold Jump while airborne for lift (legs without lift, e.g. tanks, have no jets).
        // Not on the take-off step, so the hop itself is unchanged.
        bool wantsJets = intent.JumpHeld && !grounded && stats.LiftAcceleration > 0f;
        state.Jetting = wantsJets && energy.TryDrain(stats.LiftDrain * dt, energyStats);

        // Horizontal inertia (skipped on the dash step so the dash speed is kept exactly).
        if (!state.QuickBoosted)
        {
            float topSpeed = state.Boosting ? stats.BoostSpeed : stats.MaxSpeed;
            float accel = state.Boosting ? stats.BoostAcceleration : stats.Acceleration;
            float rate = (hasInput ? accel : stats.Deceleration) * (grounded ? 1f : stats.AirControl);
            horizontal = MoveToward(horizontal, moveWorld * topSpeed, rate * dt);
        }

        // Vertical.
        float vy = state.Velocity.Y;
        if (grounded && intent.Jump) vy = stats.JumpVelocity;
        else if (grounded) vy = -GroundStickSpeed;
        else
        {
            float falling = vy - stats.Gravity * dt;
            vy = state.Jetting
                ? MathF.Max(falling, MathF.Min(falling + stats.LiftAcceleration * dt, stats.MaxLiftSpeed)) // lift never slows a faster rise
                : falling;
        }

        state.Velocity = new Vector3(horizontal.X, vy, horizontal.Y);
        energy.Update(dt, energyStats);
    }

    /// <summary>Signed shortest angle from <paramref name="from"/> to <paramref name="to"/>, in (−π, π].</summary>
    public static float AngleDelta(float from, float to) => WrapAngle(to - from);

    /// <summary>Wraps an angle into (−π, π].</summary>
    public static float WrapAngle(float angle)
    {
        angle = MathF.IEEERemainder(angle, MathF.Tau);
        return angle <= -MathF.PI ? angle + MathF.Tau : angle;
    }

    private static Vector2 MoveToward(Vector2 from, Vector2 to, float maxDelta)
    {
        var diff = to - from;
        float dist = diff.Length();
        return dist <= maxDelta || dist < 1e-6f ? to : from + diff / dist * maxDelta;
    }
}
