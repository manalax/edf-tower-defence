namespace Bulwark.Tests.UI;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Sim.Pings;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F4.7 in-engine: G tap in the mech places Attention at the crosshair, hold opens the wheel and places the
/// picked type, markers on screen / clamped to the edge, feed lines, Command View middle-click placing and
/// click-to-remove.</summary>
[TestSuite]
[RequireGodotRuntime]
public class PingUiTest
{
    private static Godot.Collections.Dictionary State(Node root) => (Godot.Collections.Dictionary)root.GetNode("Pings").Get("state");

    private static async Task Seconds(Node root, double s)
    {
        var tree = root.GetTree();
        await tree.ToSignal(tree.CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    }

    private static async Task SimSeconds(Node root, double s)
    {
        var clock = Bootstrap.Services.Get<GameClock>();
        double end = clock.SimTime + s;
        for (int i = 0; i < 600 && clock.SimTime < end; i++) await PhysicsFrames(root, 1);
    }

    [TestCase(Timeout = 120000)]
    public async Task PlaceShowAndRemovePings()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var sim = Bootstrap.Services.Get<PingSim>();
        var layer = root.GetNode("Pings");
        var rejected = new System.Collections.Generic.List<string>();
        Bootstrap.Services.Get<EventBus>().Subscribe((in Bulwark.Net.Commands.CommandRejected e) => rejected.Add($"{e.CommandId}:{e.Reason}@{e.Tick}"));
        try
        {
            await PlaceOnTerrain(mech, HeightField(), 0, 0, 0);
            var fwd = -mech.GlobalBasis.Z;
            var front = mech.GlobalPosition + fwd * 30f;

            // Tap G: Attention where the (overridden) crosshair ray hits.
            layer.Set("ray_override", new Godot.Collections.Array { front + new Vector3(0, 30, 0), Vector3.Down });
            runner.SimulateKeyPressed(Key.G);
            await PhysicsFrames(root, 3);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(sim.Pings.Count).IsEqual(1);
            AssertThat(sim.Pings[0].Type).IsEqual(PingType.Attention);
            AssertThat(new Vector2(sim.Pings[0].Point.X - front.X, sim.Pings[0].Point.Z - front.Z).Length()).IsLess(2f);
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(State(root)["on_screen"].AsInt32()).IsEqual(1);
            AssertThat(State(root)["feed"].AsGodotArray().Count).IsEqual(1);
            AssertThat(State(root)["feed"].AsGodotArray()[0].AsString()).Contains("Attention");

            // Hold: the wheel opens after 0.2 s; pointing at the Help slot and releasing places Help.
            await SimSeconds(root, 0.6); // host rate limit: 0.5 s between one player's pings
            layer.Call("begin_hold");
            await Seconds(root, 0.35);
            AssertThat(State(root)["wheel_open"].AsBool()).IsTrue();
            AssertThat(Bootstrap.PingWheelOpen).IsTrue();
            layer.Call("set_wheel_vector", Vector2.FromAngle(-Mathf.Pi * 0.5f + 3 * Mathf.Tau / 5) * 90f);
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(State(root)["wheel_selection"].AsInt32()).IsEqual(3);
            layer.Call("release_hold");
            await PhysicsFrames(root, 3);
            await CvBuildTest.ProcessFrames(root, 2);
            AssertThat(Bootstrap.PingWheelOpen).IsFalse();
            AssertThat(sim.Pings.Count).IsEqual(2);
            AssertThat(sim.Pings[1].Type).IsEqual(PingType.Help);

            // A ping behind the mech is clamped to the screen edge with an arrow.
            await SimSeconds(root, 0.6); // host rate limit: 0.5 s between one player's pings
            var behind = mech.GlobalPosition - fwd * 40f;
            layer.Set("ray_override", new Godot.Collections.Array { behind + new Vector3(0, 30, 0), Vector3.Down });
            AssertThat(layer.Call("place", 2).AsBool()).IsTrue();
            await PhysicsFrames(root, 3);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(string.Join(",", rejected)).IsEqual("");
            AssertThat(sim.Pings.Count).IsEqual(3);
            AssertThat(State(root)["edge"].AsInt32()).IsGreaterEqual(1);

            // Command View: middle-click places at the cursor; clicking your own ping removes it.
            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 5);
            await SimSeconds(root, 0.6); // host rate limit: 0.5 s between one player's pings
            var spot = mech.GlobalPosition + new Vector3(20, 0, 20);
            root.GetNode("CommandView").Set("mouse_point_override", spot);
            runner.SimulateMouseButtonPressed(MouseButton.Middle);
            await PhysicsFrames(root, 3);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(sim.Pings.Count).IsEqual(3); // cap 3: the oldest (Attention) was replaced
            var placed = sim.Pings[2];
            AssertThat(new Vector2(placed.Point.X - spot.X, placed.Point.Z - spot.Z).Length()).IsLess(1f);
            AssertThat(placed.Type).IsEqual(PingType.Attention);
            AssertThat(State(root)["map_markers"].AsInt32()).IsGreaterEqual(1);

            var cam = root.GetViewport().GetCamera3D();
            var screen = cam.UnprojectPosition(placed.Point);
            AssertThat(layer.Call("own_ping_at", screen).AsInt32()).IsEqual(placed.Id);
            runner.SimulateMouseMove(screen);
            runner.SimulateMouseButtonPressed(MouseButton.Left);
            await PhysicsFrames(root, 3);
            await CvBuildTest.ProcessFrames(root, 3);
            AssertThat(sim.Find(placed.Id)).IsNull();

            runner.SimulateKeyPressed(Key.M);
            await CvBuildTest.ProcessFrames(root, 3);
        }
        finally
        {
            Bootstrap.ResetMissionState();
        }
    }
}
