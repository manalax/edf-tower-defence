namespace Bulwark.Tests.CommandView;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Squads;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F4.5 in-engine: buy a Rifle Team from the Squads tab, select it, order Move / Hold Area / Retreat,
/// store and recall a group, and see a ragdoll when a rifleman dies.</summary>
[TestSuite]
[RequireGodotRuntime]
public class SquadUiTest
{
    private static Godot.Collections.Dictionary Ui(Node root) => (Godot.Collections.Dictionary)root.GetNode("CvSquads").Get("state");

    [TestCase(Timeout = 120000)]
    public async Task BuyOrderGroupAndRagdoll()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var squads = Bootstrap.Services.Get<SquadSim>();
        var points = Bootstrap.Services.Get<TeamPoints>();
        var fob = Bootstrap.Services.Get<FobSim>();
        var view = root.GetNode<SquadView>("SquadView");
        try
        {
            for (int i = 0; i < 120 && !fob.Active; i++) await PhysicsFrames(root, 1);
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 3);
            runner.SimulateKeyPressed(Key.Tab);
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(((Godot.Collections.Dictionary)root.GetNode("CvBuild").Get("state"))["tab"].AsInt32()).IsEqual(1);
            runner.SimulateKeyPressed(Key.Key1);
            await PhysicsFrames(root, 4);
            AssertThat(squads.Squads.Count).IsEqual(1);
            AssertThat(points.Balance).IsEqual(150);
            var sq = squads.Squads[0];
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(view.VisibleMembers).IsEqual(6);

            // Select it and right-click a ground point: Move.
            var cvs = root.GetNode("CvSquads");
            cvs.Call("select", new Godot.Collections.Array { sq.Id }, false);
            var target = fob.Position + new Vector3(25, 0, -35);
            cvs.Call("order_at", target);
            await PhysicsFrames(root, 4);
            AssertThat(sq.Order).IsEqual(SquadOrderKind.Move);
            for (int i = 0; i < 20 * 60 && new Vector2(sq.Anchor.X - target.X, sq.Anchor.Z - target.Z).Length() > 2f; i++) await PhysicsFrames(root, 1);
            AssertThat(new Vector2(sq.Anchor.X - target.X, sq.Anchor.Z - target.Z).Length()).IsLess(2f);

            // Right-click the FOB: Guard.
            cvs.Call("order_at", fob.Position);
            await PhysicsFrames(root, 4);
            AssertThat(sq.Order).IsEqual(SquadOrderKind.Guard);

            // Hold Area via the panel flow, radius from the wheel state.
            cvs.Call("begin_hold_area");
            cvs.Set("hold_radius", 20f);
            cvs.Call("confirm_hold_area", target);
            await PhysicsFrames(root, 4);
            AssertThat(sq.Order).IsEqual(SquadOrderKind.HoldArea);
            AssertThat(sq.OrderRadius).IsEqual(20f);

            // Retreat.
            cvs.Call("retreat");
            await PhysicsFrames(root, 4);
            AssertThat(sq.Order).IsEqual(SquadOrderKind.Retreat);

            // Group: store (Ctrl+F1 calls store_group; the runner can't hold modifiers reliably), clear, F1 recalls.
            cvs.Call("store_group", 0);
            cvs.Call("deselect");
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(((Godot.Collections.Array)Ui(root)["selected"]).Count).IsEqual(0);
            runner.SimulateKeyPressed(Key.F1);
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(((Godot.Collections.Array)Ui(root)["selected"]).Count).IsEqual(1);

            // A rifleman dies: ragdoll appears, then goes.
            int m = sq.Members[0];
            squads.TargetOf(m).ApplyDamage(new DamageResult(1000f, 2f), squads.Position[m], Vector3.Forward, 0);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(view.RagdollCount).IsEqual(1);
            AssertThat(view.VisibleMembers).IsEqual(5);
            for (int i = 0; i < 8 * 60 && view.RagdollCount > 0; i++) await PhysicsFrames(root, 1);
            AssertThat(view.RagdollCount).IsEqual(0);

            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 3);
        }
        finally
        {
            Bootstrap.CommandViewActive = false;
            Bootstrap.ResetMissionState();
        }
    }
}
