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

    public bool Jump;
}

/// <summary>Dynamic movement state owned by the host's mech.</summary>
public struct MechMotorState
{
    public Vector3 Velocity;
    public float BodyYaw;
}

/// <summary>
/// Pure movement model for a mech (GDD §3.1/§3.4): inertia, a body turn-rate cap, aim-relative
/// strafing (not tank controls), jump and gravity. <see cref="MechController"/> feeds the result to
/// CharacterBody3D.MoveAndSlide, then writes the post-collision velocity back.
/// </summary>
public static class MechMotor
{
    /// <summary>Downward speed applied while grounded so the body stays snapped to slopes.</summary>
    public const float GroundStickSpeed = 1f;

    public static void Step(ref MechMotorState state, in MechIntent intent, in MechMovementStats stats, bool grounded, float dt)
    {
        if (dt <= 0f) return;

        // Body yaw chases the aim at no more than TurnRate.
        float maxTurn = stats.TurnRate * dt;
        state.BodyYaw = WrapAngle(state.BodyYaw + Math.Clamp(AngleDelta(state.BodyYaw, intent.AimYaw), -maxTurn, maxTurn));

        // Horizontal: move toward the desired velocity with inertia.
        var move = intent.Move;
        float len = move.Length();
        if (len > 1f) move /= len;

        float sin = MathF.Sin(intent.AimYaw), cos = MathF.Cos(intent.AimYaw);
        var forward = new Vector2(-sin, -cos); // world XZ
        var right = new Vector2(cos, -sin);
        var desired = (right * move.X + forward * move.Y) * stats.MaxSpeed;

        bool hasInput = move.LengthSquared() > 1e-6f;
        float rate = (hasInput ? stats.Acceleration : stats.Deceleration) * (grounded ? 1f : stats.AirControl);
        var horizontal = MoveToward(new Vector2(state.Velocity.X, state.Velocity.Z), desired, rate * dt);

        // Vertical.
        float vy = state.Velocity.Y;
        if (grounded && intent.Jump) vy = stats.JumpVelocity;
        else if (grounded) vy = -GroundStickSpeed;
        else vy -= stats.Gravity * dt;

        state.Velocity = new Vector3(horizontal.X, vy, horizontal.Y);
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
