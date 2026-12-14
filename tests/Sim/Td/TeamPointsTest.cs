namespace Bulwark.Tests.Sim.Td;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Tests.Sim.Projectiles;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F3.2: the shared team-point pool (pure).</summary>
[TestSuite]
public class TeamPointsTest
{
    private static readonly EnemyStats Skitter = EnemySimTest.Skitter with { KillPoints = 5 };
    private static readonly EnemyStats Spitter = EnemyProjectilesTest.Spitter with { KillPoints = 10 };

    private static (TeamPoints Points, EventBus Events, List<PointsChanged> Changes) Make(EconomyRules? rules = null)
    {
        var events = new EventBus();
        var changes = new List<PointsChanged>();
        var points = new TeamPoints(events, new EnemyTypeTable(new[] { Skitter, Spitter }), rules ?? EconomyRules.Default);
        events.Subscribe((in PointsChanged e) => changes.Add(e));
        return (points, events, changes);
    }

    private static void Kill(EventBus events, byte type, int killer) =>
        events.Publish(new EnemyKilled(1, type, new Vector3(1, 2, 3), Vector3.Zero, 0f, killer));

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void StartsWithTheStartingPoints()
    {
        var (points, _, _) = Make();
        AssertThat(points.Balance).IsEqual(500);
        AssertThat(points.TotalEarned).IsEqual(0L);
    }

    [TestCase]
    public void EveryKillPaysItsValueToTheSharedPool()
    {
        var (points, events, changes) = Make();
        Kill(events, 0, 1);            // player 1 kills a Skitter
        Kill(events, 1, 2);            // player 2 kills a Spitter
        Kill(events, 0, FobSim.OwnerId); // the FOB turret
        AssertThat(points.Balance).IsEqual(500 + 5 + 10 + 5);
        AssertThat(points.EarnedBy(1)).IsEqual(5L);
        AssertThat(points.EarnedBy(2)).IsEqual(10L);
        AssertThat(points.EarnedBy(FobSim.OwnerId)).IsEqual(5L);
        AssertThat(points.EarnedBy(1) + points.EarnedBy(2) + points.EarnedBy(FobSim.OwnerId)).IsEqual(points.TotalEarned);
        AssertThat(changes.Count).IsEqual(3);
        AssertThat(changes[1].Delta).IsEqual(10);
        AssertThat(changes[1].Reason).IsEqual(PointsReason.Kill);
        AssertThat(changes[1].SourceId).IsEqual(2);
        AssertThat(changes[1].Balance).IsEqual(515);
        AssertThat(changes[1].Position).IsEqual(new Vector3(1, 2, 3));
    }

    [TestCase]
    public void MultiplierScalesAndRounds()
    {
        var (points, events, _) = Make(EconomyRules.Default with { KillPointsMultiplier = 1.5f });
        AssertThat(points.KillValue(0)).IsEqual(8); // 7.5 rounds away from zero
        AssertThat(points.KillValue(1)).IsEqual(15);
        Kill(events, 0, 1);
        AssertThat(points.Balance).IsEqual(508);
    }

    [TestCase]
    public void SpendingNeverOverdraws()
    {
        var (points, _, changes) = Make();
        AssertThat(points.TrySpend(300, 1)).IsTrue();
        AssertThat(points.Balance).IsEqual(200);
        AssertThat(points.TrySpend(201, 1)).IsFalse();
        AssertThat(points.Balance).IsEqual(200);
        AssertThat(points.TrySpend(-5, 1)).IsFalse();
        AssertThat(points.TrySpend(200, 1)).IsTrue();
        AssertThat(points.Balance).IsEqual(0);
        AssertThat(points.TotalSpent).IsEqual(500L);
        AssertThat(changes.Count).IsEqual(2);
        AssertThat(changes[0].Delta).IsEqual(-300);
        AssertThat(changes[0].Reason).IsEqual(PointsReason.Spend);
    }

    [TestCase]
    public void RefundAndAwardAndReset()
    {
        var (points, _, _) = Make();
        points.TrySpend(400);
        points.Refund(300);
        AssertThat(points.Balance).IsEqual(400);
        AssertThat(points.TotalEarned).IsEqual(0L); // refunds aren't earnings
        points.Award(250, PointsReason.Bonus, 1);
        AssertThat(points.Balance).IsEqual(650);
        AssertThat(points.EarnedBy(1)).IsEqual(250L);
        points.Reset(500);
        AssertThat(points.Balance).IsEqual(500);
        AssertThat(points.TotalEarned).IsEqual(0L);
        AssertThat(points.EarnedBy(1)).IsEqual(0L);
    }

    [TestCase]
    public void DebugPointsCommandOnlyInDebugBuilds()
    {
        foreach (bool debug in new[] { true, false })
        {
            var (points, events, _) = Make();
            var clock = new GameClock();
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, events);
            PointsCommands.Register(dispatcher, points, debug);
            var sender = new CommandSender(transport, registry);
            clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            sender.Send(new DebugPointsCommand { Amount = 1000 });
            sender.Send(new DebugPointsCommand { Amount = -5 });
            clock.Advance(clock.TickDelta);
            AssertThat(points.Balance).IsEqual(debug ? 1500 : 500);
        }
    }

    [TestCase]
    public void FeedKeepsOwnKillGains()
    {
        var events = new EventBus();
        var feed = new PointsFeed(events);
        events.Publish(new PointsChanged(505, 5, PointsReason.Kill, 1, new Vector3(4, 0, 4)));
        events.Publish(new PointsChanged(510, 5, PointsReason.Kill, 2, Vector3.Zero));
        events.Publish(new PointsChanged(410, -100, PointsReason.Spend, 1, Vector3.Zero));
        System.Span<(Vector3, int, double)> buf = stackalloc (Vector3, int, double)[8];
        int n = feed.Recent(1, 1000, buf);
        AssertThat(n).IsEqual(1);
        AssertThat(buf[0].Item2).IsEqual(5);
        AssertThat(feed.LastChange).IsNotEqual(0L);
    }
#pragma warning restore GdUnit0501
}
