namespace Bulwark.Tests.UI;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F5.1 in-engine on the test mission scene (mission_test.tscn; main.tscn plays the slice since F5.6): briefing with the world paused, deploy → prep countdown, Ready → wave,
/// clearing → intermission, forced victory → debrief with payout, restart → briefing; the sandbox has no mission.</summary>
[TestSuite]
[RequireGodotRuntime]
public class MissionFlowTest
{
    private static Godot.Collections.Dictionary State(Node scene) =>
        (Godot.Collections.Dictionary)scene.FindChild("MissionScreens", true, false)!.Get("state");

    /// <summary>The HUD's top-centre mission line (F5.5; was the mission strip in F5.1).</summary>
    private static string MissionLine(Node scene) =>
        ((Godot.Collections.Dictionary)scene.FindChild("Hud", true, false)!.Call("get_state"))["mission_line"].AsString();

    private static async Task SimSeconds(Node root, double s)
    {
        var clock = Bootstrap.Services.Get<GameClock>();
        double end = clock.SimTime + s;
        for (int i = 0; i < 2000 && clock.SimTime < end; i++) await PhysicsFrames(root, 1);
    }

    [TestCase(Timeout = 120000)]
    public async Task BriefingToDebrief()
    {
        bool freeze = Bootstrap.FreezeOnFail;
        Bootstrap.FreezeOnFail = false; // keep the tree running so the test can read the debrief
        var runner = ISceneRunner.Load("res://scenes/test/mission_test.tscn", autoFree: true);
        var scene = (Node)runner.Scene();
        var sim = Bootstrap.Services.Get<MissionSim>();
        var clock = Bootstrap.Services.Get<GameClock>();
        var emp = Bootstrap.Services.Get<EmplacementSim>();
        try
        {
            await CvBuildTest.ProcessFrames(scene, 3);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Briefing);
            AssertThat(clock.Paused).IsTrue();
            AssertThat(State(scene)["briefing"].AsBool()).IsTrue();
            AssertThat(State(scene)["briefing_waves"].AsInt32()).IsEqual(3);
            AssertThat(State(scene)["briefing_objectives"].AsInt32()).IsEqual(4); // F5.3
            double t0 = clock.SimTime;
            await CvBuildTest.ProcessFrames(scene, 10);
            AssertThat(clock.SimTime).IsEqual(t0);

            runner.SimulateKeyPressed(Key.Enter);
            await CvBuildTest.ProcessFrames(scene, 3);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Prep);
            AssertThat(clock.Paused).IsFalse();
            AssertThat(emp.PrepPhase).IsTrue();
            await SimSeconds(scene, 0.5);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(MissionLine(scene)).Contains("PREP");
            AssertThat(sim.PhaseTimeLeft).IsLess(60f);

            // F5.3: objectives exist from prep: the hive with its first guards, the stranded squad, markers, visuals.
            var objectives = Bootstrap.Services.Get<ObjectiveSim>();
            AssertThat(objectives.Objectives.Count).IsEqual(4);
            AssertThat(Bootstrap.Services.Get<EnemySim>().GuardCount).IsEqual(10);
            AssertThat(Bootstrap.Services.Get<Bulwark.Sim.Squads.SquadSim>().Get(objectives.Objectives[1].SquadId)).IsNotNull();
            await CvBuildTest.ProcessFrames(scene, 3);
            var layer = (Godot.Collections.Dictionary)scene.FindChild("ObjectivesLayer", true, false)!.Get("state");
            AssertThat(layer["markers"].AsInt32()).IsEqual(3);
            AssertThat(((Bulwark.Presentation.ObjectiveView)scene.FindChild("ObjectiveView", true, false)!).ShownCount).IsEqual(2);

            runner.SimulateKeyPressed(Key.Enter); // ready
            await SimSeconds(scene, 0.2);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Wave);
            AssertThat(emp.PrepPhase).IsFalse();
            AssertThat(MissionLine(scene)).Contains("WAVE  1 / 3");

            // F5.2: wave 1 spawns its own Skitters at the north spawn point over 45 s; the wave can't clear yet.
            var b = scene.GetNode<Bootstrap>("/root/Bootstrap");
            var enemies = Bootstrap.Services.Get<EnemySim>();
            var world = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>();
            var north = world.SpawnPoints[world.SpawnPointIndex("north")];
            await SimSeconds(scene, 1.0);
            AssertThat(enemies.WaveCount).IsGreater(0);
            int firstSlot = -1;
            for (int i = 0; i < enemies.Count && firstSlot < 0; i++)
                if (enemies.GuardTag[enemies.ActiveSlot(i)] == 0) firstSlot = enemies.ActiveSlot(i); // skip hive guards
            var first = enemies.Position[firstSlot];
            AssertThat(new Vector2(first.X - north.X, first.Z - north.Z).Length()).IsLess(20f);
            AssertThat(sim.SpawningDone).IsFalse();
            AssertThat(sim.WaveRemaining).IsGreater(140);
            AssertThat(b.GetSpawnActivity() & (1L << world.SpawnPointIndex("north"))).IsNotEqual(0L);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(MissionLine(scene)).Contains("LEFT");

            // F2 skip force-ends the wave: pending spawns are dropped.
            b.SendDebugMission(0);
            await SimSeconds(scene, 0.2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Intermission);
            AssertThat(Bootstrap.Services.Get<WaveSpawner>().Running).IsFalse();
            enemies.Clear();
            await SimSeconds(scene, 0.5);
            AssertThat(enemies.Count).IsEqual(0);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(MissionLine(scene)).Contains("INTERMISSION");

            // F5.3: destroying the hive closes the west spawn point.
            var spawnWorld = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>();
            objectives.DamageHive(0, 100_000f, 1);
            AssertThat(objectives.Objectives[0].Status).IsEqual(ObjectiveStatus.Complete);
            AssertThat(spawnWorld.SpawnPointEnabled[spawnWorld.SpawnPointIndex("west")]).IsFalse();

            // Force victory → debrief with the payout; Enter restarts at the briefing.
            b.SendDebugMission(1);
            await SimSeconds(scene, 0.2);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Victory);
            AssertThat(State(scene)["debrief"].AsBool()).IsTrue();
            AssertThat(State(scene)["victory"].AsBool()).IsTrue();
            // Base 4 lines + "Bonus" for the hive, plus No-Leak if no enemy reached the FOB in this short run.
            AssertThat(State(scene)["payout_lines"].AsInt32()).IsBetween(5, 6);
            AssertThat(State(scene)["debrief_objectives"].AsInt32()).IsEqual(4);
            AssertThat(State(scene)["payout_total"].AsInt32()).IsGreaterEqual(1000 + 300);

            Bootstrap.ResetMissionState(); // the reset half of the debrief's restart (no scene reload in tests)
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Briefing);
            AssertThat(clock.Paused).IsTrue();
            AssertThat(objectives.Objectives.Count).IsEqual(0);
            AssertThat(spawnWorld.SpawnPointEnabled[spawnWorld.SpawnPointIndex("west")]).IsTrue();
        }
        finally
        {
            Bootstrap.FreezeOnFail = freeze;
            clock.Paused = false;
        }
    }

    [TestCase(Timeout = 60000)]
    public async Task SandboxHasNoMission()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        await CvBuildTest.ProcessFrames(root, 3);
        AssertThat(Bootstrap.Services.Get<MissionSim>().Phase).IsEqual(MissionPhase.None);
        AssertThat(Bootstrap.Services.Get<GameClock>().Paused).IsFalse();
        AssertThat(((Godot.Collections.Dictionary)root.GetNode("MissionScreens").Get("state"))["phase"].AsInt32()).IsEqual(0);
    }
}
