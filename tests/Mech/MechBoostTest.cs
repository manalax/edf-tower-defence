namespace Bulwark.Tests.Mech;

using System;
using Bulwark.Mech;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.2: hold-boost, quick-boost and air lift, paid from energy (pure motor).</summary>
[TestSuite]
public class MechBoostTest
{
    private const float Dt = 1f / 60f;
    private static readonly MechMovementStats Stats = MechMovementStats.Default;
    private static readonly MechEnergyStats EStats = MechEnergyStats.Default;

    private static float Speed(in MechMotorState s) => MathF.Sqrt(s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z);

    private static void Run(ref MechMotorState s, ref MechEnergy e, MechIntent intent, float seconds, bool grounded = true)
    {
        int steps = (int)MathF.Round(seconds / Dt);
        for (int i = 0; i < steps; i++) MechMotor.Step(ref s, ref e, intent, Stats, EStats, grounded, Dt);
    }

#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
    [TestCase]
    public void GroundBoostRaisesTopSpeedAndDrains()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        Run(ref s, ref e, new MechIntent { Move = new Vector2(0, 1), Boost = true }, 1.0f);
        AssertThat(Speed(s)).IsEqualApprox(Stats.BoostSpeed, 1e-3f);
        AssertThat(s.Boosting).IsTrue();
        AssertThat(e.Current).IsLess(EStats.Capacity - Stats.BoostDrain * 0.9f);
    }

    [TestCase]
    public void BoostWithoutMoveInputOnGroundCostsNothing()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        Run(ref s, ref e, new MechIntent { Boost = true }, 1.0f);
        AssertThat(s.Boosting).IsFalse();
        AssertThat(e.Current).IsEqual(EStats.Capacity);
        AssertThat(Speed(s)).IsEqual(0f);
    }

    [TestCase]
    public void RedlineEndsBoostAndSpeedFallsBackToNormal()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        var boostForward = new MechIntent { Move = new Vector2(0, 1), Boost = true };
        float secondsToEmpty = EStats.Capacity / Stats.BoostDrain;
        Run(ref s, ref e, boostForward, secondsToEmpty + 0.1f);
        AssertThat(e.Redlined).IsTrue();
        AssertThat(s.Boosting).IsFalse();

        Run(ref s, ref e, boostForward, 1.0f); // still holding boost, but locked out
        AssertThat(Speed(s)).IsEqualApprox(Stats.MaxSpeed, 1e-3f);
    }

    [TestCase]
    public void QuickBoostDashesInMoveDirectionOrForward()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { Move = new Vector2(1, 0), QuickBoost = true }, Stats, EStats, true, Dt);
        AssertThat(s.QuickBoosted).IsTrue();
        AssertThat(s.Velocity.X).IsEqualApprox(Stats.QuickBoostSpeed, 1e-4f); // strafe right at yaw 0 = +X
        AssertThat(e.Current).IsEqual(EStats.Capacity - Stats.QuickBoostCost);

        s = new MechMotorState();
        e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { QuickBoost = true }, Stats, EStats, true, Dt);
        AssertThat(s.Velocity.Z).IsEqualApprox(-Stats.QuickBoostSpeed, 1e-4f); // forward = −Z
    }

    [TestCase]
    public void QuickBoostRespectsCooldownAndRedline()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        var dash = new MechIntent { QuickBoost = true };
        MechMotor.Step(ref s, ref e, dash, Stats, EStats, true, Dt);
        MechMotor.Step(ref s, ref e, dash, Stats, EStats, true, Dt);
        AssertThat(s.QuickBoosted).IsFalse(); // on cooldown
        AssertThat(e.Current).IsEqual(EStats.Capacity - Stats.QuickBoostCost);

        Run(ref s, ref e, new MechIntent(), Stats.QuickBoostCooldown);
        MechMotor.Step(ref s, ref e, dash, Stats, EStats, true, Dt);
        AssertThat(s.QuickBoosted).IsTrue();

        s = new MechMotorState();
        var empty = new MechEnergy { Current = 0f, Redlined = true };
        MechMotor.Step(ref s, ref empty, dash, Stats, EStats, true, Dt);
        AssertThat(s.QuickBoosted).IsFalse();
        AssertThat(Speed(s)).IsEqual(0f);
    }

    [TestCase]
    public void DashBleedsBackToNormalSpeed()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { Move = new Vector2(0, 1), QuickBoost = true }, Stats, EStats, true, Dt);
        Run(ref s, ref e, new MechIntent { Move = new Vector2(0, 1) }, 0.2f);
        AssertThat(Speed(s)).IsGreater(Stats.MaxSpeed); // still carrying the dash
        Run(ref s, ref e, new MechIntent { Move = new Vector2(0, 1) }, 2f);
        AssertThat(Speed(s)).IsEqualApprox(Stats.MaxSpeed, 1e-3f);
    }

    [TestCase]
    public void JumpJetsLiftUntilRedline()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        var lift = new MechIntent { JumpHeld = true };
        Run(ref s, ref e, lift, 1.0f, grounded: false);
        AssertThat(s.Velocity.Y).IsEqualApprox(Stats.MaxLiftSpeed, 1e-3f); // climbing, capped
        AssertThat(s.Jetting).IsTrue();
        AssertThat(s.Boosting).IsFalse(); // no boost needed

        Run(ref s, ref e, lift, EStats.Capacity / Stats.LiftDrain, grounded: false);
        AssertThat(e.Redlined).IsTrue();
        AssertThat(s.Velocity.Y).IsLess(0f); // lift gone, falling
    }

    [TestCase]
    public void LegsWithoutLiftHaveNoJets()
    {
        var tank = Stats with { LiftAcceleration = 0f, MaxLiftSpeed = 0f, JumpVelocity = 0f };
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { JumpHeld = true }, tank, EStats, false, Dt);
        AssertThat(s.Jetting).IsFalse();
        AssertThat(e.Current).IsEqual(EStats.Capacity);
        AssertThat(s.Velocity.Y).IsEqualApprox(-Stats.Gravity * Dt, 1e-5f);

        // And with jump velocity 0, a jump does nothing.
        s = new MechMotorState();
        MechMotor.Step(ref s, ref e, new MechIntent { Jump = true }, tank, EStats, true, Dt);
        AssertThat(s.Velocity.Y).IsEqual(0f);
    }

    [TestCase]
    public void LiftNeverSlowsAFasterRise()
    {
        var s = new MechMotorState { Velocity = new Vector3(0, Stats.JumpVelocity, 0) }; // 7 m/s > MaxLift 6
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { JumpHeld = true }, Stats, EStats, false, Dt);
        AssertThat(s.Velocity.Y).IsEqualApprox(Stats.JumpVelocity - Stats.Gravity * Dt, 1e-4f);
    }

    [TestCase]
    public void AirBoostGivesHorizontalSpeedButNoLift()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        var boost = new MechIntent { Move = new Vector2(0, 1), Boost = true };
        MechMotor.Step(ref s, ref e, boost, Stats, EStats, false, Dt);
        AssertThat(s.Boosting).IsTrue();
        AssertThat(s.Jetting).IsFalse();
        AssertThat(s.Velocity.Y).IsEqualApprox(-Stats.Gravity * Dt, 1e-5f); // falling as normal
        AssertThat(e.Current).IsEqualApprox(EStats.Capacity - Stats.BoostDrain * Dt, 1e-3f);
        Run(ref s, ref e, boost, 3f, grounded: false);
        AssertThat(Speed(s)).IsEqualApprox(Stats.BoostSpeed, 1e-2f); // air control is slower, but it gets there
    }

    [TestCase]
    public void JetsAndBoostTogetherClimbFastAndPayBoth()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { Move = new Vector2(0, 1), Boost = true, JumpHeld = true }, Stats, EStats, false, Dt);
        AssertThat(s.Boosting).IsTrue();
        AssertThat(s.Jetting).IsTrue();
        AssertThat(e.Current).IsEqualApprox(EStats.Capacity - (Stats.BoostDrain + Stats.LiftDrain) * Dt, 1e-3f);
    }

    [TestCase]
    public void HoldingJumpOnTheGroundIsJustTheHop()
    {
        var s = new MechMotorState();
        var e = MechEnergy.Full(EStats);
        MechMotor.Step(ref s, ref e, new MechIntent { Jump = true, JumpHeld = true }, Stats, EStats, true, Dt);
        AssertThat(s.Velocity.Y).IsEqual(Stats.JumpVelocity);
        AssertThat(s.Jetting).IsFalse();
        AssertThat(e.Current).IsEqual(EStats.Capacity);
    }
#pragma warning restore GdUnit0501
}
