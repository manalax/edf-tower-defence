namespace Bulwark.Tests.Sim.Td;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F3.4 in-engine: build an Autocannon in build mode, watch it drop in and kill Skitters, upgrade it with U,
/// sell it with X.</summary>
[TestSuite]
[RequireGodotRuntime]
public class EmplacementSandboxTest
{
    private static Godot.Collections.Dictionary State(Node root) => (Godot.Collections.Dictionary)root.GetNode("BuildMode").Get("state");

    [TestCase(Timeout = 120000)]
    public async Task BuildDeployFightUpgradeSell()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var input = root.GetNode<LocalMechInput>("LocalMechInput");
        var build = Bootstrap.Services.Get<BuildService>();
        var sim = Bootstrap.Services.Get<EmplacementSim>();
        var points = Bootstrap.Services.Get<TeamPoints>();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var view = root.GetNode<EmplacementView>("EmplacementView");
        var hf = HeightField();
        try
        {
            for (int i = 0; i < 120 && build.Grid is null; i++) await PhysicsFrames(root, 1);
            var zone = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().BuildZones[0];
            var c = zone.GetCenter();
            await PlaceOnTerrain(mech, hf, c.X, c.Y + 12f, 0f);
            input.Aim.Reset(0f, -0.45f);
            await PhysicsFrames(root, 10);

            runner.SimulateKeyPressed(Key.B);
            runner.SimulateKeyPressed(Key.Key1);
            await PhysicsFrames(root, 5);
            AssertThat(State(root)["valid"].AsBool()).OverrideFailureMessage($"reason: {State(root)["reason"]}").IsTrue();
            AssertThat(root.GetNode("BuildMode").Call("try_place").AsBool()).IsTrue();
            await PhysicsFrames(root, 10);
            AssertThat(sim.Count).IsEqual(1);
            var ac = sim.All[0];
            AssertThat(points.Balance).IsEqual(200);
            AssertThat(view.IsDroneVisible(ac.Id)).IsTrue();

            // Aiming at it while deploying: the label says so.
            await PhysicsFrames(root, 3);
            AssertThat(State(root)["aimed_id"].AsInt32()).IsEqual(ac.Id);
            AssertThat(State(root)["label"].AsString()).Contains("DEPLOYING");

            for (int i = 0; i < 240 && !ac.Deployed; i++) await PhysicsFrames(root, 1);
            AssertThat(ac.Deployed).IsTrue();
            await PhysicsFrames(root, 5);
            AssertThat(view.IsDroneVisible(ac.Id)).IsFalse();

            // Skitters passing at ~25 m: the Autocannon shoots them (it isn't their target).
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), ac.Centre + new Vector3(-25, 0, 0), 12, 4f);
            var kills = Bootstrap.Services.Get<Bulwark.Sim.Combat.KillStats>();
            for (int i = 0; i < 360 && kills.KillsBy(EmplacementSim.SourceIdOf(ac.Id)) < 2; i++) await PhysicsFrames(root, 1);
            AssertThat(kills.KillsBy(EmplacementSim.SourceIdOf(ac.Id))).IsGreaterEqual(2);
            enemies.Clear();

            // U upgrades (200 pts), X sells for 50% of 500.
            points.Award(500, PointsReason.Debug, 1);
            int before = points.Balance;
            runner.SimulateKeyPressed(Key.U);
            await PhysicsFrames(root, 6);
            AssertThat(ac.Tier).IsEqual(1);
            AssertThat(points.Balance).IsEqual(before - 200);
            AssertThat(State(root)["aimed_tier"].AsInt32()).IsEqual(2);
            before = points.Balance;
            runner.SimulateKeyPressed(Key.X);
            await PhysicsFrames(root, 6);
            AssertThat(sim.Count).IsEqual(0);
            AssertThat(points.Balance).IsEqual(before + 250);
            AssertThat(view.NodeCount).IsEqual(0);
            runner.SimulateKeyPressed(Key.B);
            await PhysicsFrames(root, 2);
        }
        finally
        {
            Bootstrap.BuildModeActive = false;
            enemies.Clear();
            Bootstrap.ResetMissionState();
        }
    }
}
