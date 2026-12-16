namespace Bulwark.Tests.Sim.Td;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F3.4 in-engine (driven through the F4.3 Command View build UI): an Autocannon drops in by drone,
/// then kills passing Skitters.</summary>
[TestSuite]
[RequireGodotRuntime]
public class EmplacementSandboxTest
{
    [TestCase(Timeout = 120000)]
    public async Task DropsInThenFights()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var build = Bootstrap.Services.Get<BuildService>();
        var sim = Bootstrap.Services.Get<EmplacementSim>();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var view = root.GetNode<EmplacementView>("EmplacementView");
        try
        {
            for (int i = 0; i < 120 && build.Grid is null; i++) await PhysicsFrames(root, 1);
            var zone = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().BuildZones[0];
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 3);
            runner.SimulateKeyPressed(Key.Key1);
            root.GetNode("CommandView").Set("mouse_point_override", new Vector3(zone.GetCenter().X, 0, zone.GetCenter().Y));
            await CvBuildTest.ProcessFrames(root, 3);
            root.GetNode("CvBuild").Call("click", false);
            await PhysicsFrames(root, 6);
            AssertThat(sim.Count).IsEqual(1);
            var ac = sim.All[0];
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(view.IsDroneVisible(ac.Id)).IsTrue();
            for (int i = 0; i < 240 && !ac.Deployed; i++) await PhysicsFrames(root, 1);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(view.IsDroneVisible(ac.Id)).IsFalse();

            // Leave Command View first: a mech in Hold mode (F4.2) would compete with the turret for the kills.
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 3);
            await PhysicsFrames(root, 3);
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), ac.Centre + new Vector3(-25, 0, 0), 12, 4f);
            var kills = Bootstrap.Services.Get<KillStats>();
            for (int i = 0; i < 360 && kills.KillsBy(EmplacementSim.SourceIdOf(ac.Id)) < 2; i++) await PhysicsFrames(root, 1);
            AssertThat(kills.KillsBy(EmplacementSim.SourceIdOf(ac.Id))).IsGreaterEqual(2);
        }
        finally
        {
            Bootstrap.CommandViewActive = false;
            enemies.Clear();
            Bootstrap.ResetMissionState();
        }
    }
}
