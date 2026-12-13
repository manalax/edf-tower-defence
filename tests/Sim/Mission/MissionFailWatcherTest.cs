namespace Bulwark.Tests.Sim.Mission;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Mission;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.9: all players Downed → fail after the beat; a revive in the beat cancels; debug mech command.</summary>
[TestSuite]
public class MissionFailWatcherTest
{
    private const float Dt = 1f / 30f;

    private sealed class FakeMech : IMechInputSink, IDownable, IDebugRepairable
    {
        public bool IsDowned { get; set; }
        public int Repairs;
        public void SetIntent(in MechIntent intent) { }
        public MechMovementStats Stats => MechMovementStats.Default;
        public Vector3 WorldPosition => Vector3.Zero;
        public void DebugDown() => IsDowned = true;
        public void DebugRepair() { IsDowned = false; Repairs++; }
    }

    private static (MechRegistry Mechs, MissionFailWatcher Watcher, List<MissionFailed> Fails) Make()
    {
        var mechs = new MechRegistry();
        var events = new EventBus();
        var fails = new List<MissionFailed>();
        events.Subscribe((in MissionFailed e) => fails.Add(e));
        return (mechs, new MissionFailWatcher(mechs, events), fails);
    }

    [TestCase]
    public void SoloDownedFailsAfterTheBeat()
    {
        var (mechs, w, fails) = Make();
        var mech = new FakeMech();
        mechs.Register(1, mech);
        for (int i = 0; i < 90; i++) w.SimTick(i, Dt);
        AssertThat(w.State).IsEqual(MissionState.Running);
        mech.IsDowned = true;
        int ticks = 0;
        while (w.State != MissionState.Failed && ticks < 500) { w.SimTick(100 + ticks, Dt); ticks++; }
        AssertThat(ticks * Dt).IsEqualApprox(3f, 2 * Dt);
        AssertThat(fails.Count).IsEqual(1);
        AssertThat(fails[0].Cause).IsEqual(MissionFailWatcher.AllDownedCause);
        AssertThat(fails[0].SecondsSurvived).IsEqualApprox(3f + 3f, 3 * Dt);
        for (int i = 0; i < 60; i++) w.SimTick(1000 + i, Dt);
        AssertThat(fails.Count).IsEqual(1); // fires once
        w.Reset();
        mech.IsDowned = false;
        w.SimTick(2000, Dt);
        AssertThat(w.State).IsEqual(MissionState.Running);
        AssertThat(w.SecondsSurvived).IsEqualApprox(Dt, 1e-6);
    }

    [TestCase]
    public void ReviveDuringTheBeatCancels()
    {
        var (mechs, w, fails) = Make();
        var mech = new FakeMech { IsDowned = true };
        mechs.Register(1, mech);
        for (int i = 0; i < 60; i++) w.SimTick(i, Dt);
        AssertThat(w.State).IsEqual(MissionState.FailPending);
        AssertThat(w.CountdownLeft).IsEqualApprox(1f, 2 * Dt);
        mech.IsDowned = false;
        w.SimTick(61, Dt);
        AssertThat(w.State).IsEqual(MissionState.Running);
        mech.IsDowned = true;
        for (int i = 0; i < 60; i++) w.SimTick(100 + i, Dt);
        AssertThat(w.State).IsEqual(MissionState.FailPending); // the beat restarted from 3 s
        AssertThat(fails.Count).IsEqual(0);
    }

    [TestCase]
    public void OnlyAllDownedFails()
    {
        var (mechs, w, fails) = Make();
        var a = new FakeMech { IsDowned = true };
        var b = new FakeMech();
        mechs.Register(1, a);
        mechs.Register(2, b);
        for (int i = 0; i < 300; i++) w.SimTick(i, Dt);
        AssertThat(fails.Count).IsEqual(0);
        b.IsDowned = true;
        for (int i = 0; i < 100; i++) w.SimTick(300 + i, Dt);
        AssertThat(fails.Count).IsEqual(1);

        var (empty, w2, fails2) = Make();
        for (int i = 0; i < 300; i++) w2.SimTick(i, Dt); // no mechs: nothing to fail
        AssertThat(fails2.Count).IsEqual(0);
    }

    [TestCase]
    public void DebugMechCommandActsOnTheSendersMechInDebugBuildsOnly()
    {
        foreach (bool debug in new[] { true, false })
        {
            var clock = new GameClock();
            var events = new EventBus();
            var mechs = new MechRegistry();
            var mech = new FakeMech();
            mechs.Register(PeerIds.Host, mech);
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, events);
            DebugMechCommands.Register(dispatcher, mechs, debug);
            var sender = new CommandSender(transport, registry);
            clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            int rejected = 0;
            events.Subscribe((in CommandRejected _) => rejected++);

            sender.Send(new DebugMechCommand { Action = DebugMechAction.Down });
            clock.Advance(clock.TickDelta);
            AssertThat(mech.IsDowned).IsEqual(debug);
            sender.Send(new DebugMechCommand { Action = DebugMechAction.Repair });
            clock.Advance(clock.TickDelta);
            AssertThat(mech.Repairs).IsEqual(debug ? 1 : 0);
            sender.Send(new DebugMechCommand { Action = (DebugMechAction)7 });
            clock.Advance(clock.TickDelta);
            AssertThat(rejected).IsEqual(debug ? 1 : 3);
        }
    }
}
