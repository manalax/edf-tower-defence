namespace Bulwark.Tests.Mech;

using Bulwark.Mech;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F1.2 AC: energy behaves per GDD §3.1 and redline recovers at 30%.</summary>
[TestSuite]
public class MechEnergyTest
{
    private const float Dt = 1f / 60f;
    private static readonly MechEnergyStats Stats = MechEnergyStats.Default;

    [TestCase]
    public void StartsFullAndDrains()
    {
        var e = MechEnergy.Full(Stats);
        AssertThat(e.Current).IsEqual(Stats.Capacity);
        AssertThat(e.TryDrain(100f, Stats)).IsTrue();
        AssertThat(e.Current).IsEqual(Stats.Capacity - 100f);
        AssertThat(e.Redlined).IsFalse();
    }

    [TestCase]
    public void DrainingToZeroRedlinesAndLocksOutAllUse()
    {
        var e = MechEnergy.Full(Stats);
        AssertThat(e.TryDrain(Stats.Capacity + 50f, Stats)).IsTrue();
        AssertThat(e.Current).IsEqual(0f);
        AssertThat(e.Redlined).IsTrue();
        AssertThat(e.TryDrain(1f, Stats)).IsFalse();
        AssertThat(e.TryBurst(1f, Stats)).IsFalse();
    }

    [TestCase]
    public void BurstCanRedlineFromPartialEnergy()
    {
        var e = new MechEnergy { Current = 100f };
        AssertThat(e.TryBurst(250f, Stats)).IsTrue();
        AssertThat(e.Current).IsEqual(0f);
        AssertThat(e.Redlined).IsTrue();
    }

    [TestCase]
    public void RegenWaitsForDelayAndDelayResetsOnUse()
    {
        var e = MechEnergy.Full(Stats);
        e.TryDrain(500f, Stats);
        Step(ref e, Stats.RegenDelay * 0.5f);
        AssertThat(e.Current).IsEqual(500f);

        e.TryDrain(10f, Stats); // resets the delay
        Step(ref e, Stats.RegenDelay * 0.9f);
        AssertThat(e.Current).IsEqual(490f);

        Step(ref e, Stats.RegenDelay * 0.1f + 0.5f);
        AssertThat(e.Current).IsGreater(490f + Stats.Regen * 0.4f);
    }

    [TestCase]
    public void RegenCapsAtCapacity()
    {
        var e = MechEnergy.Full(Stats);
        e.TryDrain(1f, Stats);
        Step(ref e, 10f);
        AssertThat(e.Current).IsEqual(Stats.Capacity);
    }

    [TestCase]
    public void RedlineStaysBelow30PercentAndClearsAt30Percent()
    {
        var e = MechEnergy.Full(Stats);
        e.TryDrain(Stats.Capacity, Stats);
        AssertThat(e.Redlined).IsTrue();

        while (e.Fraction(Stats) < 0.29f)
        {
            e.Update(Dt, Stats);
            AssertThat(e.Redlined).IsTrue();
            AssertThat(e.TryDrain(1f, Stats)).IsFalse(); // still locked out, and failed use doesn't reset regen
        }
        while (e.Redlined) e.Update(Dt, Stats);
        float fraction = e.Fraction(Stats);
        AssertThat(fraction).IsGreaterEqual(0.30f);
        AssertThat(fraction).IsLess(0.30f + Stats.Regen * Dt / Stats.Capacity + 1e-5f); // cleared on the first step at/over 30%
        AssertThat(e.TryDrain(1f, Stats)).IsTrue();
    }

    [TestCase]
    public void RecoveryTimingMatchesStats()
    {
        var e = MechEnergy.Full(Stats);
        e.TryDrain(Stats.Capacity, Stats);
        float t = 0f;
        while (e.Redlined)
        {
            e.Update(Dt, Stats);
            t += Dt;
        }
        float expected = Stats.RegenDelay + Stats.Capacity * Stats.RedlineRecoverFraction / Stats.Regen; // 0.4 + 0.75 s
        AssertThat(t).IsEqualApprox(expected, 2 * Dt);
    }

    private static void Step(ref MechEnergy e, float seconds)
    {
        int steps = (int)System.MathF.Round(seconds / Dt);
        for (int i = 0; i < steps; i++) e.Update(Dt, Stats);
    }
}
