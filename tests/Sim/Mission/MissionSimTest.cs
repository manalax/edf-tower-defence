namespace Bulwark.Tests.Sim.Mission;

using System.Collections.Generic;
using System.Linq;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F5.1: phase flow, ready ownership, wave clearing, victory/defeat, payout and gates (pure).</summary>
#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
[TestSuite]
public class MissionSimTest
{
    private const float Dt = 1f / 30f;

    internal static MissionStats Mission(int waves = 2) => new()
    {
        Id = "mission.test", DisplayName = "Test", PrepSeconds = 10f, IntermissionSeconds = 5f, StartingPoints = 800,
        Waves = System.Linq.Enumerable.Range(0, waves).Select(_ => new WaveStats { MaxDuration = 30f }).ToArray(),
        BasePayout = 1000, PerWavePayout = 300, CreditsPerKillPoint = 1f, FobBonusFraction = 0.5f, DefeatFraction = 0.5f,
    };

    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly EnemySim Enemies;
        public readonly TeamPoints Points;
        public readonly EmplacementSim Emplacements;
        public readonly MissionFailWatcher Watcher;
        public readonly MissionSim Sim;
        public readonly CommandSender Sender;
        public readonly CommandDispatcher Dispatcher;
        public readonly List<CommandRejected> Rejected = new();
        public readonly List<WaveCleared> Cleared = new();
        public readonly List<MissionVictory> Victories = new();

        public Rig(int waves = 2)
        {
            World.SetMap(EnemySimTest.Slope(), null);
            World.SetObjectives(new Vector3(0, 0, 80), 14f, new[] { new Vector3(0, 0, -80) });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter });
            Enemies = new EnemySim(types, World, Events);
            Points = new TeamPoints(Events, types, EconomyRules.Default);
            var build = new BuildService(World, null, Events, new EmplacementTable(new[] { Bulwark.Tests.Sim.Td.EmplacementSimTest.Barricade }), BuildRules.Default);
            Emplacements = new EmplacementSim(build, World, Events);
            Watcher = new MissionFailWatcher(new MechRegistry(), Events);
            Sim = new MissionSim(Events) { Enemies = Enemies, Points = Points, Emplacements = Emplacements, Watcher = Watcher };
            Sim.Attach();
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            Dispatcher = new CommandDispatcher(registry, Events);
            MissionCommands.Register(Dispatcher, Sim, debugBuild: true);
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, Dispatcher), CommandPump.TickOrder);
            Clock.Register(Enemies, -400);
            Clock.Register(Sim, MissionSim.TickOrder);
            Clock.Register(Watcher, MissionFailWatcher.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
            Events.Subscribe((in WaveCleared e) => Cleared.Add(e));
            Events.Subscribe((in MissionVictory e) => Victories.Add(e));
            Sim.Load(Mission(waves));
        }

        public void Send<T>(T cmd) where T : struct, ICommand
        {
            Sender.Send(cmd);
            Clock.Advance(Clock.TickDelta);
        }

        public void Seconds(float s)
        {
            int n = (int)System.MathF.Ceiling(s / Dt);
            for (int i = 0; i < n; i++) Clock.Advance(Clock.TickDelta);
        }
    }

    [TestCase]
    public void BriefingPrepWaveIntermissionVictory()
    {
        var rig = new Rig(2);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Briefing);
        AssertThat(rig.Points.Balance).IsEqual(800);
        AssertThat(rig.Watcher.Enabled).IsFalse();
        rig.Seconds(20f); // the briefing doesn't advance by itself in the sim
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Briefing);

        AssertThat(rig.Sim.Deploy()).IsTrue();
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Prep);
        AssertThat(rig.Emplacements.PrepPhase).IsTrue();
        AssertThat(rig.Watcher.Enabled).IsTrue();
        rig.Seconds(9.5f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Prep);
        rig.Seconds(1f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        AssertThat(rig.Sim.CurrentWave).IsEqual(0);
        AssertThat(rig.Emplacements.PrepPhase).IsFalse();

        // An enemy alive holds the wave; killing it clears it after the grace.
        ushort id = rig.Enemies.Spawn(0, new Vector3(0, 0, -60));
        rig.Seconds(5f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        rig.Enemies.Despawn(rig.Enemies.SlotOf(id), DespawnReason.Killed);
        rig.Seconds(MissionSim.ClearGrace - 0.5f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        rig.Seconds(1f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Intermission);
        AssertThat(rig.Cleared.Count).IsEqual(1);
        AssertThat(rig.Cleared[0].Forced).IsFalse();
        AssertThat(rig.Sim.PhaseTimeLeft).IsGreater(4f);

        // Host Ready ends the intermission; clearing the last wave wins.
        rig.Send(new MissionReadyCommand());
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        AssertThat(rig.Sim.CurrentWave).IsEqual(1);
        rig.Seconds(MissionSim.ClearGrace + 0.5f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Victory);
        AssertThat(rig.Victories.Count).IsEqual(1);
        AssertThat(rig.Sim.WavesCleared).IsEqual(2);
        AssertThat(rig.Watcher.Enabled).IsFalse();
    }

    [TestCase]
    public void ReadyOnlyFromHostAndOnlyBetweenWaves()
    {
        var rig = new Rig();
        rig.Sim.Deploy();
        AssertThat(rig.Sim.CheckReady(2)).IsEqual(RejectReason.NotPermitted);
        rig.Send(new MissionReadyCommand());
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        rig.Send(new MissionReadyCommand());
        AssertThat(rig.Rejected.Count).IsEqual(1);
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.InvalidState);
    }

    [TestCase]
    public void SpawningNotDoneHoldsAndMaxDurationForces()
    {
        var rig = new Rig();
        rig.Sim.Deploy();
        rig.Sim.Ready();
        rig.Sim.SetSpawningDone(false);
        rig.Seconds(10f);
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        rig.Seconds(21f); // past MaxDuration (30 s)
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Intermission);
        AssertThat(rig.Cleared[0].Forced).IsTrue();
    }

    [TestCase]
    public void FailBecomesDefeatWithCause()
    {
        var rig = new Rig();
        rig.Events.Publish(new MissionFailed("ignored in briefing", 0, 0));
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Briefing);
        rig.Sim.Deploy();
        rig.Sim.Ready();
        rig.Events.Publish(new MissionFailed(MissionFailWatcher.FobDestroyedCause, 10, 5));
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Defeat);
        AssertThat(rig.Sim.Cause).IsEqual(MissionFailWatcher.FobDestroyedCause);
    }

    [TestCase]
    public void DebugSkipAndForceVictory()
    {
        var rig = new Rig(3);
        rig.Send(new DebugMissionCommand { Action = 0 }); // briefing: refused
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.InvalidState);
        rig.Sim.Deploy();
        rig.Send(new DebugMissionCommand { Action = 0 });
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Wave);
        rig.Enemies.Spawn(0, new Vector3(0, 0, -60));
        rig.Send(new DebugMissionCommand { Action = 0 });
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Intermission);
        AssertThat(rig.Cleared[0].Forced).IsTrue();
        rig.Send(new DebugMissionCommand { Action = 1 });
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Victory);
        rig.Sim.Reset();
        AssertThat(rig.Sim.Phase).IsEqual(MissionPhase.Briefing);
        AssertThat(rig.Sim.CurrentWave).IsEqual(-1);
    }

    [TestCase]
    public void PayoutFormula()
    {
        var m = Mission(5);
        var win = MissionPayout.Compute(m, true, 5, 420, 0.8f);
        AssertThat(MissionPayout.Total(win)).IsEqual(1000 + 1500 + 420 + 400);
        var lose = MissionPayout.Compute(m, false, 3, 200, 0f);
        AssertThat(MissionPayout.Total(lose)).IsEqual((int)(0.5f * 900) + (int)(0.5f * 200));
    }

    [TestCase]
    public void KillPointsCountOnlyKills()
    {
        var rig = new Rig();
        rig.Points.Award(1000, PointsReason.Debug, 1);
        rig.Points.Award(50, PointsReason.Bonus, 1);
        AssertThat(rig.Points.KillPointsEarned).IsEqual(0L);
        ushort id = rig.Enemies.Spawn(0, new Vector3(0, 0, -60));
        int slot = rig.Enemies.SlotOf(id);
        rig.Events.Publish(new EnemyKilled(id, 0, rig.Enemies.Position[slot], Vector3.Zero, 0f, 1));
        AssertThat(rig.Points.KillPointsEarned).IsEqual((long)rig.Points.KillValue(0));
    }

    [TestCase]
    public void UnloadedIsSandbox()
    {
        var events = new EventBus();
        var watcher = new MissionFailWatcher(new MechRegistry(), events);
        var sim = new MissionSim(events) { Watcher = watcher };
        sim.Attach();
        AssertThat(sim.Phase).IsEqual(MissionPhase.None);
        AssertThat(watcher.Enabled).IsTrue();
        AssertThat(sim.Deploy()).IsFalse();
    }
}
#pragma warning restore GdUnit0501
