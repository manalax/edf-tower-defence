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

/// <summary>F5.1 in-engine on main.tscn: briefing with the world paused, deploy → prep countdown, Ready → wave,
/// clearing → intermission, forced victory → debrief with payout, restart → briefing; the sandbox has no mission.</summary>
[TestSuite]
[RequireGodotRuntime]
public class MissionFlowTest
{
    private static Godot.Collections.Dictionary State(Node scene) =>
        (Godot.Collections.Dictionary)scene.FindChild("MissionScreens", true, false)!.Get("state");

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
        var runner = ISceneRunner.Load("res://scenes/main.tscn", autoFree: true);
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
            AssertThat(State(scene)["strip"].AsString()).Contains("PREP");
            AssertThat(sim.PhaseTimeLeft).IsLess(60f);

            runner.SimulateKeyPressed(Key.Enter); // ready
            await SimSeconds(scene, 0.2);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Wave);
            AssertThat(emp.PrepPhase).IsFalse();
            AssertThat(State(scene)["strip"].AsString()).Contains("WAVE  1 / 3");

            // Spawn via the debug command; the wave holds while they live and clears once they're gone.
            var b = scene.GetNode<Bootstrap>("/root/Bootstrap");
            b.SendDebugSwarm(1, 10);
            await SimSeconds(scene, 0.3);
            AssertThat(Bootstrap.Services.Get<EnemySim>().Count).IsGreater(0);
            await SimSeconds(scene, MissionSim.ClearGrace + 0.5);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Wave);
            Bootstrap.Services.Get<EnemySim>().Clear();
            await SimSeconds(scene, MissionSim.ClearGrace + 0.5);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Intermission);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(State(scene)["strip"].AsString()).Contains("INTERMISSION");

            // Force victory → debrief with the payout; Enter restarts at the briefing.
            b.SendDebugMission(1);
            await SimSeconds(scene, 0.2);
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Victory);
            AssertThat(State(scene)["debrief"].AsBool()).IsTrue();
            AssertThat(State(scene)["victory"].AsBool()).IsTrue();
            AssertThat(State(scene)["payout_lines"].AsInt32()).IsEqual(4);
            AssertThat(State(scene)["payout_total"].AsInt32()).IsGreaterEqual(1000 + 300);

            Bootstrap.ResetMissionState(); // the reset half of the debrief's restart (no scene reload in tests)
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(sim.Phase).IsEqual(MissionPhase.Briefing);
            AssertThat(clock.Paused).IsTrue();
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
