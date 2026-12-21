namespace Bulwark.Tests.Sim.Mission;

using System.Linq;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Net.Commands;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Targets;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F5.6: the vertical slice mission's data, and that it locks the gameplay debug commands on main.tscn.</summary>
[TestSuite]
[RequireGodotRuntime]
public class SliceMissionTest
{
    [TestCase]
    public void SliceDataIsValidAndReferencesTheGreybox()
    {
        var catalog = DefCatalog.LoadFromFolders(DefCatalog.DefaultFolders);
        AssertThat(catalog.TryGet<MissionDef>("mission.slice", out var def)).IsTrue();
        AssertThat(def!.Validate()).IsEmpty();
        var m = def.ToStats();
        AssertThat(m.DisplayName).IsEqual("Hold the Line");
        AssertThat(m.Waves.Select(w => w.Groups.Sum(g => g.Count)).ToArray()).IsEqual(new[] { 120, 210, 360, 560, 900 });
        AssertThat(m.Objectives.Select(o => o.Kind).ToArray()).IsEqual(new[] { ObjectiveKind.Hive, ObjectiveKind.Cache, ObjectiveKind.NoLeak });
        AssertThat(m.AllowDebugCommands).IsFalse();
        AssertThat(m.PrepSeconds).IsEqual(90f);
        AssertThat(m.StartingPoints).IsEqual(-1); // the economy default (500)
        var problems = m.CheckRefs(e => catalog.TryGet<EnemyDef>(e, out _), new[] { "north", "west", "east" },
            marker => marker is "hive_west" or "cache_east", sq => catalog.TryGet<DefBase>(sq, out _));
        AssertThat(problems).IsEmpty();
        // The test mission keeps its debug commands.
        AssertThat(catalog.TryGet<MissionDef>("mission.greybox_test", out var test) && test!.AllowDebugCommands).IsTrue();
    }

    [TestCase(Timeout = 90000)]
    public async Task MainPlaysTheSliceWithDebugCommandsLocked()
    {
        bool freeze = Bootstrap.FreezeOnFail;
        Bootstrap.FreezeOnFail = false;
        var runner = ISceneRunner.Load("res://scenes/main.tscn", autoFree: true);
        var scene = (Node)runner.Scene();
        var clock = Bootstrap.Services.Get<GameClock>();
        try
        {
            await CvBuildTest.ProcessFrames(scene, 3);
            var screens = (Godot.Collections.Dictionary)scene.FindChild("MissionScreens", true, false)!.Get("state");
            AssertThat(screens["briefing_name"].AsString()).IsEqual("Hold the Line");
            AssertThat(screens["briefing_waves"].AsInt32()).IsEqual(5);
            AssertThat(screens["briefing_objectives"].AsInt32()).IsEqual(3);
            // The playtest has no training dummies (the sandbox keeps them).
            AssertThat(Bootstrap.Services.Get<DummyTargets>().Count).IsEqual(0);

            var b = scene.GetNode<Bootstrap>("/root/Bootstrap");
            var sim = Bootstrap.Services.Get<MissionSim>();
            var enemies = Bootstrap.Services.Get<EnemySim>();
            var dispatcher = Bootstrap.Services.Get<CommandDispatcher>();
            b.DeployMission();
            await PhysicsFrames(scene, 3);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Prep);
            AssertThat(b.GetDebugCommandsAllowed()).IsFalse();

            // F6-equivalent spawn and F2 skip are refused host-side.
            long rejected = dispatcher.RejectedCount;
            b.SendDebugSwarm(1, 100);
            await PhysicsFrames(scene, 3);
            AssertThat(dispatcher.RejectedCount).IsEqual(rejected + 1);
            AssertThat(dispatcher.LastRejectReason).IsEqual(RejectReason.NotPermitted);
            AssertThat(enemies.WaveCount).IsEqual(0); // only the hive's guards exist
            b.SendDebugMission(0);
            await PhysicsFrames(scene, 3);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Prep);
            AssertThat(dispatcher.LastRejectReason).IsEqual(RejectReason.NotPermitted);

            // Ready (not a debug command) still works; wave 1 spawns on its own at the north point.
            b.SendMissionReady();
            await PhysicsFrames(scene, 3);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Wave);
            var clockEnd = clock.SimTime + 2.0;
            for (int i = 0; i < 400 && clock.SimTime < clockEnd; i++) await PhysicsFrames(scene, 1);
            AssertThat(enemies.WaveCount).IsGreater(0);
        }
        finally
        {
            Bootstrap.Services.Get<EnemySim>().Clear();
            Bootstrap.FreezeOnFail = freeze;
            clock.Paused = false;
        }
    }

    [TestCase(Timeout = 60000)]
    public async Task SandboxStillAcceptsDebugCommands()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        await CvBuildTest.ProcessFrames(root, 3);
        var b = root.GetNode<Bootstrap>("/root/Bootstrap");
        AssertThat(b.GetDebugCommandsAllowed()).IsTrue();
        AssertThat(Bootstrap.Services.Get<DummyTargets>().Count).IsEqual(2);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        b.SendDebugSwarm(1, 10);
        await PhysicsFrames(root, 3);
        AssertThat(enemies.Count).IsEqual(10);
        enemies.Clear();
    }
}
