namespace Bulwark.Tests.UI;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Squads;
using Bulwark.Sim.Swarm;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F5.5 in-engine on the test mission scene (mission_test.tscn): the radar (contacts, FOB, rim-clamped objectives, routes, hidden in Command
/// View), the top-centre mission line, and ally markers for squads and a stand-in second player.</summary>
[TestSuite]
[RequireGodotRuntime]
public class HudV2Test
{
    private sealed class StandInMech : IMechInputSink, IDownable, IAllyStatus
    {
        public Vector3 At;
        public bool IsDowned { get; set; }
        public float AllyAP => IsDowned ? 0f : 6000f;
        public float AllyMaxAP => 9000f;
        public void SetIntent(in MechIntent intent) { }
        public MechMovementStats Stats => MechMovementStats.Default;
        public Vector3 WorldPosition => At;
    }

    private static Node Hud(Node scene) => scene.FindChild("Hud", true, false)!;

    private static Godot.Collections.Dictionary Radar(Node scene) => (Godot.Collections.Dictionary)Hud(scene).Call("get_radar_state");

    private static Godot.Collections.Dictionary Allies(Node scene) => (Godot.Collections.Dictionary)Hud(scene).Call("get_allies_state");

    [TestCase(Timeout = 120000)]
    public async Task RadarMissionLineAndAllies()
    {
        bool freeze = Bootstrap.FreezeOnFail;
        Bootstrap.FreezeOnFail = false;
        var runner = ISceneRunner.Load("res://scenes/test/mission_test.tscn", autoFree: true);
        var scene = (Node)runner.Scene();
        var clock = Bootstrap.Services.Get<GameClock>();
        var reg = Bootstrap.Services.Get<MechRegistry>();
        var standIn = new StandInMech();
        try
        {
            await CvBuildTest.ProcessFrames(scene, 3);
            var b = scene.GetNode<Bootstrap>("/root/Bootstrap");
            b.DeployMission();
            await CvBuildTest.ProcessFrames(scene, 3);
            AssertThat(((Godot.Collections.Dictionary)Hud(scene).Call("get_state"))["mission_line"].AsString()).Contains("PREP");

            // Enemies 60 m ahead of the mech show on the radar; the FOB is in range, objectives clamp to the rim.
            var mech = b.GetLocalMech()!;
            var enemies = Bootstrap.Services.Get<EnemySim>();
            byte skitter = enemies.Types.TypeIdOf("enemy.skitter");
            for (int i = 0; i < 20; i++) enemies.Spawn(skitter, mech.GlobalPosition + new Vector3(i - 10, 0, -60));
            // The flow field is solved on a worker after the map loads; the route arrows need it.
            var world = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>();
            for (int i = 0; i < 600 && world.Flow is null; i++) await PhysicsFrames(scene, 1);
            await CvBuildTest.ProcessFrames(scene, 3);
            var radar = Radar(scene);
            AssertThat(radar["visible"].AsBool()).IsTrue();
            AssertThat(radar["dots"].AsInt32()).IsGreaterEqual(20);
            AssertThat(radar["fob"].AsString()).IsEqual("in");
            GD.Print($"[F5.5] mech at {mech.GlobalPosition}, objectives in {radar["objectives_in"]}, rim {radar["objectives_rim"]}");
            AssertThat(radar["objectives_in"].AsInt32() + radar["objectives_rim"].AsInt32()).IsEqual(3);
            AssertThat(radar["objectives_rim"].AsInt32()).IsGreaterEqual(1);
            AssertThat(radar["routes"].AsInt32()).IsGreater(0);
            GD.Print($"[F5.5] radar binning {b.LastRadarMs:F3} ms with {enemies.Count} enemies");

            // Ally markers: your squad, and a second player (stand-in) with REVIVE once Downed.
            var squads = Bootstrap.Services.Get<SquadSim>();
            Bootstrap.Services.Get<Bulwark.Sim.Td.TeamPoints>().Award(1000, Bulwark.Sim.Td.PointsReason.Debug, b.GetLocalPeer());
            AssertThat(squads.Buy(0, b.GetLocalPeer())).IsNotNull();
            standIn.At = mech.GlobalPosition + new Vector3(8, 0, -20);
            reg.Register(2, standIn);
            await PhysicsFrames(scene, 4);
            await CvBuildTest.ProcessFrames(scene, 3);
            var allies = Allies(scene);
            AssertThat(allies["squads"].AsInt32()).IsEqual(1);
            AssertThat(allies["players"].AsInt32()).IsEqual(1);
            AssertThat(allies["revive"].AsInt32()).IsEqual(0);
            AssertThat(Radar(scene)["allies"].AsInt32()).IsEqual(1);
            standIn.IsDowned = true;
            await CvBuildTest.ProcessFrames(scene, 2);
            AssertThat(Allies(scene)["revive"].AsInt32()).IsEqual(1);

            // Ready → wave: the mission line shows the wave, what's left and the mission clock.
            b.SendMissionReady();
            await PhysicsFrames(scene, 4);
            await CvBuildTest.ProcessFrames(scene, 2);
            var line = ((Godot.Collections.Dictionary)Hud(scene).Call("get_state"))["mission_line"].AsString();
            AssertThat(line).Contains("WAVE  1 / 3").Contains("LEFT").Contains(":");

            // Command View hides the radar and ally markers.
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(scene, 3);
            AssertThat(Radar(scene)["visible"].AsBool()).IsFalse();
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(scene, 2);
        }
        finally
        {
            // The sims are autoload services shared across tests: leave no enemies or squads behind.
            Bootstrap.Services.Get<EnemySim>().Clear();
            Bootstrap.Services.Get<SquadSim>().Reset();
            reg.Unregister(2, standIn);
            Bootstrap.FreezeOnFail = freeze;
            clock.Paused = false;
        }
    }

    [TestCase(Timeout = 60000)]
    public async Task SandboxHasNoMissionLine()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        await CvBuildTest.ProcessFrames(root, 3);
        var s = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
        AssertThat(s["mission_line"].AsString()).IsEqual("");
        AssertThat(((Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_radar_state"))["visible"].AsBool()).IsTrue();
    }
}
