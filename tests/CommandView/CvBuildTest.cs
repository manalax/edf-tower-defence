namespace Bulwark.Tests.CommandView;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F4.3 in-engine: build bar, ghost, placing (Shift multi), refusals, selection panel, upgrade, two-step
/// sell, T routes, and B doing nothing any more. The mouse's ground point is set through the CommandView test hook.</summary>
[TestSuite]
[RequireGodotRuntime]
public class CvBuildTest
{
    private static Godot.Collections.Dictionary State(Node root) => (Godot.Collections.Dictionary)root.GetNode("CvBuild").Get("state");

    /// <summary>The UI updates in _process; the test runner can step several physics frames per process frame.</summary>
    internal static async Task ProcessFrames(Node root, int n)
    {
        var tree = root.GetTree();
        for (int i = 0; i < n; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    private static async Task Aim(Node root, Vector3 p)
    {
        root.GetNode("CommandView").Set("mouse_point_override", p);
        await ProcessFrames(root, 3);
    }

    [TestCase(Timeout = 120000)]
    public async Task PlaceSelectUpgradeSell()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var build = Bootstrap.Services.Get<BuildService>();
        var sim = Bootstrap.Services.Get<EmplacementSim>();
        var points = Bootstrap.Services.Get<TeamPoints>();
        try
        {
            for (int i = 0; i < 120 && build.Grid is null; i++) await PhysicsFrames(root, 1);
            var zone = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().BuildZones[0];
            var c = zone.GetCenter();
            var spotA = new Vector3(c.X - 10, 0, c.Y);
            var spotB = new Vector3(c.X + 10, 0, c.Y);
            var spotC = new Vector3(c.X + 20, 0, c.Y + 8);

            // B does nothing now (the temporary build mode is gone).
            runner.SimulateKeyPressed(Key.B);
            await PhysicsFrames(root, 2);
            AssertThat(root.GetNodeOrNull("BuildMode")).IsNull();

            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 3);
            await ProcessFrames(root, 5);
            AssertThat(State(root)["mode"].AsString()).IsEqual("idle");

            // 1 = Autocannon: the ghost follows the "mouse" and is valid in the zone.
            runner.SimulateKeyPressed(Key.Key1);
            await Aim(root, spotA);
            AssertThat(State(root)["mode"].AsString()).IsEqual("placing");
            AssertThat(State(root)["valid"].AsBool()).OverrideFailureMessage($"reason {State(root)["reason"]}").IsTrue();
            AssertThat(State(root)["ghost_visible"].AsBool()).IsTrue();
            AssertThat(State(root)["lines"].AsBool()).IsTrue(); // range ring
            runner.SimulateMouseButtonPressed(MouseButton.Left);
            await PhysicsFrames(root, 4);
            AssertThat(sim.Count).IsEqual(1);
            AssertThat(points.Balance).IsEqual(200);
            AssertThat(State(root)["mode"].AsString()).IsEqual("idle");

            // 2 = Barricade with Shift: stays placing; RMB cancels.
            runner.SimulateKeyPressed(Key.Key2);
            await Aim(root, spotB);
            AssertThat(State(root)["valid"].AsBool()).IsTrue();
            root.GetNode("CvBuild").Call("click", true);
            await PhysicsFrames(root, 4);
            AssertThat(sim.Count).IsEqual(2);
            AssertThat(State(root)["mode"].AsString()).IsEqual("placing");
            // R rotates the ghost.
            runner.SimulateKeyPressed(Key.R);
            await PhysicsFrames(root, 2);
            AssertThat(State(root)["rotation"].AsInt32()).IsEqual(1);
            // Outside the zone: refused with a reason, nothing placed.
            await Aim(root, new Vector3(zone.End.X + 30, 0, c.Y));
            AssertThat(State(root)["valid"].AsBool()).IsFalse();
            AssertThat(State(root)["reason"].AsString()).IsEqual("Outside build zone");
            root.GetNode("CvBuild").Call("click", false);
            await PhysicsFrames(root, 3);
            AssertThat(sim.Count).IsEqual(2);
            runner.SimulateMouseButtonPressed(MouseButton.Right);
            await PhysicsFrames(root, 2);
            AssertThat(State(root)["mode"].AsString()).IsEqual("idle");

            // Unaffordable: 100 left → the Autocannon card is greyed and refuses.
            AssertThat(points.Balance).IsEqual(100);
            AssertThat(((Godot.Collections.Array)State(root)["cards_affordable"])[0].AsBool()).IsFalse();
            runner.SimulateKeyPressed(Key.Key1);
            await Aim(root, spotC);
            AssertThat(State(root)["mode"].AsString()).IsEqual("idle");

            // Select the Autocannon (after it lands): panel shows tier 1 and a sell value.
            for (int i = 0; i < 240 && !sim.All[0].Deployed; i++) await PhysicsFrames(root, 1);
            await Aim(root, sim.All[0].Centre);
            root.GetNode("CvBuild").Call("click", false);
            await PhysicsFrames(root, 3);
            AssertThat(State(root)["mode"].AsString()).IsEqual("selected");
            AssertThat(State(root)["panel_tier"].AsInt32()).IsEqual(1);
            AssertThat(State(root)["panel_sell_value"].AsInt32()).IsEqual(150);

            // U upgrades (200 pts).
            points.Award(500, PointsReason.Debug, 1);
            int before = points.Balance;
            runner.SimulateKeyPressed(Key.U);
            await PhysicsFrames(root, 5);
            AssertThat(sim.All[0].Tier).IsEqual(1);
            AssertThat(points.Balance).IsEqual(before - 200);
            AssertThat(State(root)["panel_tier"].AsInt32()).IsEqual(2);

            // X once arms, X again sells for 50 % of 500.
            before = points.Balance;
            int count = sim.Count;
            runner.SimulateKeyPressed(Key.X);
            await PhysicsFrames(root, 3);
            AssertThat(State(root)["sell_armed"].AsBool()).IsTrue();
            AssertThat(sim.Count).IsEqual(count);
            runner.SimulateKeyPressed(Key.X);
            await PhysicsFrames(root, 5);
            AssertThat(sim.Count).IsEqual(count - 1);
            AssertThat(points.Balance).IsEqual(before + 250);
            AssertThat(State(root)["mode"].AsString()).IsEqual("idle");

            // T toggles the route arrows.
            var overlay = root.GetNode<CommandViewOverlay>("CommandViewOverlay");
            bool routes = overlay.ShowRoutes;
            runner.SimulateKeyPressed(Key.T);
            await PhysicsFrames(root, 2);
            AssertThat(overlay.ShowRoutes).IsEqual(!routes);

            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 3);
            AssertThat(Bootstrap.CommandViewActive).IsFalse();
        }
        finally
        {
            Bootstrap.CommandViewActive = false;
            Bootstrap.ResetMissionState();
        }
    }
}
