namespace Bulwark.Tests.Mech;

using Bulwark.Mech;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.8: knockdown gauge, phases, immunity, early get-up (pure).</summary>
[TestSuite]
public class MechKnockdownTest
{
    private const float Stability = 100f;
    private const float Dt = 1f / 60f;
    private static readonly KnockdownRules Rules = KnockdownRules.Default;

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void HitsBelowTheMinimumNeverCount()
    {
        var s = new MechKnockdown();
        for (int i = 0; i < 1000; i++)
            AssertThat(MechKnockdown.AddImpulse(ref s, 24f, Vector3.Back, Stability, Rules)).IsFalse();
        AssertThat(s.Gauge).IsEqual(0f);
        AssertThat(MechKnockdown.AddImpulse(ref s, 25f, Vector3.Back, Stability, Rules)).IsFalse();
        AssertThat(s.Gauge).IsEqual(25f);
    }

    [TestCase]
    public void HitsWithinTheWindowKnockDownAndResetTheGauge()
    {
        var s = new MechKnockdown();
        AssertThat(MechKnockdown.AddImpulse(ref s, 60f, Vector3.Right, Stability, Rules)).IsFalse();
        MechKnockdown.Step(ref s, 0.1f, false, Stability, Rules); // drains 10
        AssertThat(s.Gauge).IsEqualApprox(50f, 1e-3f);
        AssertThat(MechKnockdown.AddImpulse(ref s, 60f, Vector3.Right, Stability, Rules)).IsTrue();
        AssertThat(s.Phase).IsEqual(KnockdownPhase.Tumbling);
        AssertThat(s.Gauge).IsEqual(0f);
        AssertThat(s.Overload).IsEqualApprox(1.1f, 1e-3f);
        AssertThat(s.HitDir.Normalized().X).IsEqualApprox(1f, 1e-4f);
        AssertThat(s.CanAct).IsFalse();
    }

    [TestCase]
    public void SpacedOutHitsDrainAway()
    {
        var s = new MechKnockdown();
        for (int i = 0; i < 10; i++)
        {
            AssertThat(MechKnockdown.AddImpulse(ref s, 60f, Vector3.Right, Stability, Rules)).IsFalse();
            for (int k = 0; k < 60; k++) MechKnockdown.Step(ref s, Dt, false, Stability, Rules); // 1 s drains 100
            AssertThat(s.Gauge).IsEqual(0f);
        }
    }

    [TestCase]
    public void PhasesRunToGetUpThenImmunity()
    {
        var s = new MechKnockdown();
        MechKnockdown.AddImpulse(ref s, 150f, Vector3.Right, Stability, Rules);
        for (int k = 0; k < 30; k++) MechKnockdown.Step(ref s, Dt, false, Stability, Rules);
        AssertThat(s.Phase).IsEqual(KnockdownPhase.Tumbling);
        // Immune while down.
        AssertThat(MechKnockdown.AddImpulse(ref s, 500f, Vector3.Right, Stability, Rules)).IsFalse();
        MechKnockdown.Step(ref s, Dt, true, Stability, Rules);
        AssertThat(s.Phase).IsEqual(KnockdownPhase.Resting);
        int restFrames = 0;
        while (s.Phase == KnockdownPhase.Resting) { MechKnockdown.Step(ref s, Dt, true, Stability, Rules); restFrames++; }
        AssertThat(restFrames * Dt).IsEqualApprox(Rules.RestSeconds, 2 * Dt);
        AssertThat(s.Phase).IsEqual(KnockdownPhase.GettingUp);
        int upFrames = 0;
        while (s.Phase == KnockdownPhase.GettingUp) { MechKnockdown.Step(ref s, Dt, true, Stability, Rules); upFrames++; }
        AssertThat(upFrames * Dt).IsEqualApprox(Rules.GetUpSeconds, 2 * Dt);
        AssertThat(s.CanAct).IsTrue();
        AssertThat(s.ImmunityLeft).IsEqualApprox(Rules.ImmunitySeconds, 1e-4f);
        // Immune after standing: no build-up at all.
        AssertThat(MechKnockdown.AddImpulse(ref s, 500f, Vector3.Right, Stability, Rules)).IsFalse();
        AssertThat(s.Gauge).IsEqual(0f);
        for (int k = 0; k < 91; k++) MechKnockdown.Step(ref s, Dt, false, Stability, Rules);
        AssertThat(s.ImmunityLeft).IsEqual(0f);
        AssertThat(MechKnockdown.AddImpulse(ref s, 500f, Vector3.Right, Stability, Rules)).IsTrue();
    }

    [TestCase]
    public void HardCapEndsAnEndlessTumble()
    {
        var s = new MechKnockdown();
        MechKnockdown.AddImpulse(ref s, 150f, Vector3.Right, Stability, Rules);
        int frames = 0;
        while (s.Phase == KnockdownPhase.Tumbling && frames < 1000) { MechKnockdown.Step(ref s, Dt, false, Stability, Rules); frames++; }
        AssertThat(s.Phase).IsEqual(KnockdownPhase.GettingUp);
        AssertThat(frames * Dt).IsEqualApprox(Rules.MaxSeconds, 2 * Dt);
    }

    [TestCase]
    public void EarlyGetUpNeedsRestTimeAndEnergy()
    {
        var energyStats = MechEnergyStats.Default;
        var energy = MechEnergy.Full(energyStats);
        var s = new MechKnockdown();
        MechKnockdown.AddImpulse(ref s, 150f, Vector3.Right, Stability, Rules);
        AssertThat(MechKnockdown.TryEarlyGetUp(ref s, ref energy, energyStats, Rules)).IsFalse(); // tumbling
        MechKnockdown.Step(ref s, Dt, true, Stability, Rules);
        for (int k = 0; k < 40; k++) MechKnockdown.Step(ref s, Dt, true, Stability, Rules); // ~0.67 s at rest
        AssertThat(MechKnockdown.TryEarlyGetUp(ref s, ref energy, energyStats, Rules)).IsFalse();
        for (int k = 0; k < 10; k++) MechKnockdown.Step(ref s, Dt, true, Stability, Rules);
        AssertThat(s.CanGetUpEarly(Rules)).IsTrue();

        var redlined = energy;
        redlined.Redlined = true;
        var copy = s;
        AssertThat(MechKnockdown.TryEarlyGetUp(ref copy, ref redlined, energyStats, Rules)).IsFalse();

        float before = energy.Current;
        AssertThat(MechKnockdown.TryEarlyGetUp(ref s, ref energy, energyStats, Rules)).IsTrue();
        AssertThat(s.Phase).IsEqual(KnockdownPhase.GettingUp);
        AssertThat(before - energy.Current).IsEqualApprox(Rules.EarlyGetUpEnergy, 1e-3f);
    }
#pragma warning restore GdUnit0501
}
