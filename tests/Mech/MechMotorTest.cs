namespace Bulwark.Tests.Mech;

using System;
using Bulwark.Mech;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.1: inertia, turn-rate cap, aim-relative movement, jump and gravity (pure, no engine).</summary>
[TestSuite]
public class MechMotorTest
{
    private const float Dt = 1f / 60f;
    private static readonly MechMovementStats Stats = MechMovementStats.Default;

    private static float HorizontalSpeed(in MechMotorState s) => MathF.Sqrt(s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z);

    private static void Run(ref MechMotorState s, MechIntent intent, float seconds, bool grounded = true)
    {
        int steps = (int)MathF.Round(seconds / Dt);
        for (int i = 0; i < steps; i++) MechMotor.Step(ref s, intent, Stats, grounded, Dt);
    }

#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
    [TestCase]
    public void AccelerationIsGradual()
    {
        var s = new MechMotorState();
        var forward = new MechIntent { Move = new Vector2(0, 1) };
        Run(ref s, forward, 0.1f);
        AssertThat(HorizontalSpeed(s)).IsLess(Stats.MaxSpeed * 0.25f);

        Run(ref s, forward, Stats.MaxSpeed / Stats.Acceleration);
        AssertThat(HorizontalSpeed(s)).IsEqualApprox(Stats.MaxSpeed, 1e-3f);
        Run(ref s, forward, 2f);
        AssertThat(HorizontalSpeed(s)).IsLessEqual(Stats.MaxSpeed + 1e-4f);
    }

    [TestCase]
    public void InertiaCarriesTheMechAfterRelease()
    {
        var s = new MechMotorState { Velocity = new Vector3(0, 0, -Stats.MaxSpeed) };
        Run(ref s, new MechIntent(), 0.2f);
        AssertThat(HorizontalSpeed(s)).IsGreater(Stats.MaxSpeed * 0.5f);
        Run(ref s, new MechIntent(), Stats.MaxSpeed / Stats.Deceleration);
        AssertThat(HorizontalSpeed(s)).IsLess(1e-3f);
    }

    [TestCase]
    public void YawNeverExceedsTurnRateCap()
    {
        var rng = new Random(99);
        var s = new MechMotorState();
        float maxStep = Stats.TurnRate * Dt + 1e-5f;
        var intent = new MechIntent();
        for (int i = 0; i < 10_000; i++)
        {
            if (i % 20 == 0) intent.AimYaw = (float)(rng.NextDouble() * 4 * Math.PI - 2 * Math.PI); // includes wrap
            float before = s.BodyYaw;
            MechMotor.Step(ref s, intent, Stats, true, Dt);
            AssertThat(MathF.Abs(MechMotor.AngleDelta(before, s.BodyYaw))).IsLessEqual(maxStep);
        }
    }

    [TestCase]
    public void BodyTurnsTheShortWayAcrossTheSeam()
    {
        var s = new MechMotorState { BodyYaw = MathF.PI - 0.1f };
        MechMotor.Step(ref s, new MechIntent { AimYaw = -MathF.PI + 0.1f }, Stats, true, Dt);
        // Shortest path is +0.2 rad through ±π, so yaw increases (wrapping), not decreases.
        AssertThat(MechMotor.AngleDelta(MathF.PI - 0.1f, s.BodyYaw)).IsGreater(0f);
    }

    [TestCase]
    public void BodyReachesAimAndStops()
    {
        var s = new MechMotorState();
        var intent = new MechIntent { AimYaw = MechMovementStats.Deg(90) };
        Run(ref s, intent, 1.0f); // 150°/s → 0.6 s needed
        AssertThat(s.BodyYaw).IsEqualApprox(MechMovementStats.Deg(90), 1e-4f);
    }

    [TestCase]
    public void MovementIsRelativeToAim()
    {
        // Aim yaw 90° (facing −X): forward input moves toward −X, strafe right moves toward −Z.
        var s = new MechMotorState();
        Run(ref s, new MechIntent { Move = new Vector2(0, 1), AimYaw = MathF.PI / 2 }, 2f);
        AssertThat(s.Velocity.X).IsLess(-Stats.MaxSpeed * 0.99f);
        AssertThat(MathF.Abs(s.Velocity.Z)).IsLess(1e-3f);

        s = new MechMotorState();
        Run(ref s, new MechIntent { Move = new Vector2(1, 0), AimYaw = MathF.PI / 2 }, 2f);
        AssertThat(s.Velocity.Z).IsLess(-Stats.MaxSpeed * 0.99f);
    }

    [TestCase]
    public void DiagonalIsNotFaster()
    {
        var s = new MechMotorState();
        Run(ref s, new MechIntent { Move = new Vector2(1, 1) }, 3f);
        AssertThat(HorizontalSpeed(s)).IsEqualApprox(Stats.MaxSpeed, 1e-3f);
    }

    [TestCase]
    public void JumpOnlyFromGroundThenGravity()
    {
        var s = new MechMotorState();
        MechMotor.Step(ref s, new MechIntent { Jump = true }, Stats, grounded: true, Dt);
        AssertThat(s.Velocity.Y).IsEqual(Stats.JumpVelocity);

        MechMotor.Step(ref s, new MechIntent { Jump = true }, Stats, grounded: false, Dt);
        AssertThat(s.Velocity.Y).IsEqualApprox(Stats.JumpVelocity - Stats.Gravity * Dt, 1e-4f);

        var grounded = new MechMotorState();
        MechMotor.Step(ref grounded, new MechIntent(), Stats, grounded: true, Dt);
        AssertThat(grounded.Velocity.Y).IsEqual(-MechMotor.GroundStickSpeed);
    }

    [TestCase]
    public void AirControlIsReduced()
    {
        var ground = new MechMotorState();
        var air = new MechMotorState();
        var forward = new MechIntent { Move = new Vector2(0, 1) };
        Run(ref ground, forward, 0.25f, grounded: true);
        Run(ref air, forward, 0.25f, grounded: false);
        AssertThat(HorizontalSpeed(air)).IsEqualApprox(HorizontalSpeed(ground) * Stats.AirControl, 1e-3f);
    }
#pragma warning restore GdUnit0501

    [TestCase]
    public void WrapAngleRange()
    {
        AssertThat(MechMotor.WrapAngle(3 * MathF.PI)).IsEqualApprox(MathF.PI, 1e-5f);
        AssertThat(MechMotor.WrapAngle(-MathF.PI)).IsEqualApprox(MathF.PI, 1e-5f);
        AssertThat(MechMotor.WrapAngle(0.5f)).IsEqualApprox(0.5f, 1e-6f);
        AssertThat(MechMotor.AngleDelta(MathF.PI - 0.1f, -MathF.PI + 0.1f)).IsEqualApprox(0.2f, 1e-5f);
    }
}
