namespace Bulwark.Tests.Core;

using System.Diagnostics;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class RollingStatTest
{
    [TestCase]
    public void EmptyIsZero()
    {
        var s = new RollingStat(4);
        AssertThat(s.Average).IsEqual(0d);
        AssertThat(s.Max).IsEqual(0d);
        AssertThat(s.Count).IsEqual(0);
    }

    [TestCase]
    public void AveragesAndMaxOverWindow()
    {
        var s = new RollingStat(3);
        s.Add(1);
        s.Add(5);
        AssertThat(s.Average).IsEqual(3d);
        AssertThat(s.Max).IsEqual(5d);
        s.Add(3);
        s.Add(2); // evicts 1
        AssertThat(s.Count).IsEqual(3);
        AssertThat(s.Average).IsEqualApprox(10d / 3d, 1e-12);
        s.Add(1); // evicts 5
        AssertThat(s.Max).IsEqual(3d);
        AssertThat(s.Last).IsEqual(1d);
    }

    [TestCase]
    public void ClearResets()
    {
        var s = new RollingStat(2);
        s.Add(7);
        s.Clear();
        AssertThat(s.Count).IsEqual(0);
        AssertThat(s.Average).IsEqual(0d);
        s.Add(2);
        AssertThat(s.Average).IsEqual(2d);
    }

    [TestCase]
    public void ClockMeasuresTimeSpentInTicks()
    {
        var clock = new GameClock();
        clock.Register(new BusyTickable(milliseconds: 2));
        clock.Advance(clock.TickDelta * 2);
        AssertThat(clock.LastAdvanceTicks).IsEqual(2);
        AssertThat(clock.LastAdvanceMs).IsGreaterEqual(4d);

        clock.Advance(clock.TickDelta * 0.1);
        AssertThat(clock.LastAdvanceTicks).IsEqual(0);
        AssertThat(clock.LastAdvanceMs).IsLess(1d);
    }

    private sealed class BusyTickable : ISimTickable
    {
        private readonly double _ms;

        public BusyTickable(double milliseconds) => _ms = milliseconds;

        public void SimTick(long tick, float dt)
        {
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < _ms) { }
        }
    }
}
