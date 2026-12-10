namespace Bulwark.Tests.Core;

using System.Collections.Generic;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class GameClockTest
{
    private const double Tick = 1.0 / 30.0;

    private sealed class Recorder : ISimTickable
    {
        private readonly string _name;
        private readonly List<string> _log;
        public readonly List<long> Ticks = new();
        public float LastDt;

        public Recorder(string name = "", List<string>? log = null)
        {
            _name = name;
            _log = log ?? new List<string>();
        }

        public void SimTick(long tick, float dt)
        {
            Ticks.Add(tick);
            LastDt = dt;
            _log.Add($"{_name}{tick}");
        }
    }

    [TestCase]
    public void DefaultsTo30Hz()
    {
        var clock = new GameClock();
        AssertThat(clock.TickRate).IsEqual(30);
        AssertThat(clock.TickDelta).IsEqualApprox(Tick, 1e-12);
        AssertThat(clock.Tick).IsEqual(0L);
    }

    [TestCase]
    public void LessThanOneTickRunsNothingAndSetsAlpha()
    {
        var clock = new GameClock();
        AssertThat(clock.Advance(Tick * 0.25)).IsEqual(0);
        AssertThat(clock.Tick).IsEqual(0L);
        AssertThat(clock.Alpha).IsEqualApprox(0.25f, 1e-5f);
    }

    [TestCase]
    public void ExactlyOneTickRunsOneTick()
    {
        var clock = new GameClock();
        AssertThat(clock.Advance(Tick)).IsEqual(1);
        AssertThat(clock.Tick).IsEqual(1L);
        AssertThat(clock.Alpha).IsEqualApprox(0f, 1e-5f);
    }

    [TestCase]
    public void AccumulatesAcrossFrames()
    {
        var clock = new GameClock();
        AssertThat(clock.Advance(Tick * 0.6)).IsEqual(0);
        AssertThat(clock.Advance(Tick * 0.6)).IsEqual(1);
        AssertThat(clock.Alpha).IsEqualApprox(0.2f, 1e-5f);
    }

    [TestCase]
    public void SixtyFramesAt60HzGiveExactly30Ticks()
    {
        var clock = new GameClock();
        for (int i = 0; i < 60; i++) clock.Advance(1.0 / 60.0);
        AssertThat(clock.Tick).IsEqual(30L);
        AssertThat(clock.SimTime).IsEqualApprox(1.0, 1e-9);
    }

    [TestCase]
    public void LongRunAt144HzDoesNotDrift()
    {
        var clock = new GameClock();
        for (int i = 0; i < 144 * 600; i++) clock.Advance(1.0 / 144.0); // 10 minutes
        AssertThat(clock.Tick).IsEqual(30L * 600);
    }

    [TestCase]
    public void AlphaStaysInUnitRange()
    {
        var clock = new GameClock();
        var rng = new System.Random(1234);
        for (int i = 0; i < 10_000; i++)
        {
            clock.Advance(rng.NextDouble() * 0.05);
            AssertThat(clock.Alpha >= 0f && clock.Alpha < 1f).IsTrue();
        }
    }

    [TestCase]
    public void HitchIsCappedAndExcessDropped()
    {
        var clock = new GameClock(30, maxTicksPerFrame: 5);
        AssertThat(clock.Advance(1.0 + Tick * 0.5)).IsEqual(5);
        AssertThat(clock.Tick).IsEqual(5L);
        AssertThat(clock.DroppedTime).IsEqualApprox(25 * Tick, 1e-9);
        AssertThat(clock.Alpha).IsEqualApprox(0.5f, 1e-4f); // fractional part survives

        // Next normal frame proceeds normally: no backlog.
        AssertThat(clock.Advance(Tick)).IsEqual(1);
    }

    [TestCase]
    public void PausedRunsNothing()
    {
        var clock = new GameClock { Paused = true };
        AssertThat(clock.Advance(1.0)).IsEqual(0);
        AssertThat(clock.Alpha).IsEqual(0f);
        clock.Paused = false;
        AssertThat(clock.Advance(Tick)).IsEqual(1);
    }

    [TestCase]
    public void TimeScaleScalesSimTime()
    {
        var clock = new GameClock { TimeScale = 2f };
        AssertThat(clock.Advance(Tick)).IsEqual(2);
        clock.TimeScale = 0f;
        AssertThat(clock.Advance(Tick)).IsEqual(0);
    }

    [TestCase]
    public void NegativeDeltaThrows()
    {
        var clock = new GameClock();
        AssertThrown(() => clock.Advance(-0.01)).IsInstanceOf<System.ArgumentOutOfRangeException>();
    }

    [TestCase]
    public void TickablesReceiveEachTickWithFixedDt()
    {
        var clock = new GameClock();
        var rec = new Recorder();
        clock.Register(rec);
        clock.Advance(Tick * 3);
        AssertThat(rec.Ticks).ContainsExactly(1L, 2L, 3L);
        AssertThat(rec.LastDt).IsEqualApprox((float)Tick, 1e-7f);
    }

    [TestCase]
    public void TickablesRunByOrderThenRegistration()
    {
        var log = new List<string>();
        var clock = new GameClock();
        clock.Register(new Recorder("late", log), order: 10);
        clock.Register(new Recorder("a", log), order: 0);
        clock.Register(new Recorder("b", log), order: 0);
        clock.Register(new Recorder("early", log), order: -5);
        clock.Advance(Tick);
        AssertThat(log).ContainsExactly("early1", "a1", "b1", "late1");
    }

    [TestCase]
    public void UnregisteredTickableStopsReceivingTicks()
    {
        var clock = new GameClock();
        var rec = new Recorder();
        clock.Register(rec);
        clock.Advance(Tick);
        AssertThat(clock.Unregister(rec)).IsTrue();
        clock.Advance(Tick);
        AssertThat(rec.Ticks).ContainsExactly(1L);
    }

    [TestCase]
    public void DoubleRegistrationThrows()
    {
        var clock = new GameClock();
        var rec = new Recorder();
        clock.Register(rec);
        AssertThrown(() => clock.Register(rec)).IsInstanceOf<System.InvalidOperationException>();
    }
}
