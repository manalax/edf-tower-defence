namespace Bulwark.Tests.Core;

using System;
using System.Linq;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class DebugStatsTest
{
    [TestCase]
    public void PushStatHoldsAssignedValue()
    {
        var stats = new DebugStats();
        var enemies = stats.Add("Swarm", "enemies");
        enemies.Value = 1234;
        AssertThat(stats.Find("Swarm", "enemies")!.FormattedValue).IsEqual("1234");
        AssertThat(enemies.IsProvider).IsFalse();
    }

    [TestCase]
    public void ProviderStatUpdatesOnRefresh()
    {
        var stats = new DebugStats();
        double source = 1.5;
        var stat = stats.AddProvider("Sim", "ms", () => source, "0.00");
        stats.Refresh();
        AssertThat(stat.FormattedValue).IsEqual("1.50");
        source = 2.25;
        AssertThat(stat.FormattedValue).IsEqual("1.50"); // unchanged until refreshed
        stats.Refresh();
        AssertThat(stat.FormattedValue).IsEqual("2.25");
    }

    [TestCase]
    public void FormattingIsCultureInvariant()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var stat = new DebugStats().Add("Net", "bytes", "N0");
            stat.Value = 1234567;
            AssertThat(stat.FormattedValue).IsEqual("1,234,567");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [TestCase]
    public void StatsAreGroupedByCategoryInFirstRegistrationOrder()
    {
        var stats = new DebugStats();
        stats.Add("Sim", "a");
        stats.Add("Net", "b");
        stats.Add("Sim", "c");
        stats.Add("Swarm", "d");
        stats.Add("Net", "e");
        var order = stats.Stats.Select(s => $"{s.Category}/{s.Name}").ToArray();
        AssertThat(order).ContainsExactly("Sim/a", "Sim/c", "Net/b", "Net/e", "Swarm/d");
    }

    [TestCase]
    public void DuplicateRegistrationThrows()
    {
        var stats = new DebugStats();
        stats.Add("Sim", "tick");
        AssertThrown(() => stats.Add("Sim", "tick")).IsInstanceOf<InvalidOperationException>();
        AssertThrown(() => stats.AddProvider("Sim", "tick", () => 0)).IsInstanceOf<InvalidOperationException>();
        AssertThrown(() => stats.Add("", "x")).IsInstanceOf<ArgumentException>();
    }

    [TestCase]
    public void GetOrAddReturnsExistingStat()
    {
        var stats = new DebugStats();
        var a = stats.GetOrAdd("UI", "widgets");
        var b = stats.GetOrAdd("UI", "widgets");
        AssertThat(ReferenceEquals(a, b)).IsTrue();
        AssertThat(stats.Stats.Count).IsEqual(1);
    }

    [TestCase]
    public void RemovalAndVersion()
    {
        var stats = new DebugStats();
        int v0 = stats.Version;
        var a = stats.Add("Swarm", "a");
        stats.Add("Swarm", "b");
        stats.Add("Net", "c");
        AssertThat(stats.Version).IsEqual(v0 + 3);

        AssertThat(stats.Remove(a)).IsTrue();
        AssertThat(stats.Remove(a)).IsFalse();
        AssertThat(stats.RemoveCategory("Swarm")).IsEqual(1);
        AssertThat(stats.Stats.Count).IsEqual(1);
        AssertThat(stats.Version).IsEqual(v0 + 5);
    }

    [TestCase]
    public void SettingPushValueDoesNotAllocate()
    {
        var stats = new DebugStats();
        var stat = stats.Add("Swarm", "alive");
        stat.Value = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) stat.Value = i;
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
}
