namespace Bulwark.Tests.CommandView;

using System;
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

/// <summary>F4.1 in-engine: Command View toggle, camera controls, overlays (heatmap/icons, routes, rings), HUD.</summary>
[TestSuite]
[RequireGodotRuntime]
public class CommandViewTest
{
    private static Godot.Collections.Dictionary State(Node root) => (Godot.Collections.Dictionary)root.GetNode("CommandView").Get("state");

    [TestCase(Timeout = 120000)]
    public async Task ToggleControlsOverlaysAndHud()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var cvNode = root.GetNode("CommandView");
        var overlay = root.GetNode<CommandViewOverlay>("CommandViewOverlay");
        var enemies = Bootstrap.Services.Get<EnemySim>();
        try
        {
            await PhysicsFrames(root, 20);
            var mechCam = root.GetViewport().GetCamera3D();

            // Enter: camera switches, the mech holds still and holds fire.
            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 3);
            AssertThat(State(root)["active"].AsBool()).IsTrue();
            AssertThat(Bootstrap.CommandViewActive).IsTrue();
            AssertThat(cvNode.Call("is_camera_current").AsBool()).IsTrue();
            AssertThat(root.GetViewport().GetCamera3D()).IsNotEqual(mechCam);
            var start = mech.GlobalPosition;
            long shots = mech.ShotsFired;
            Input.ActionPress("move_forward");
            Input.ActionPress("fire_left");
            await PhysicsFrames(root, 30);
            Input.ActionRelease("fire_left");
            var focusAfterW = State(root)["focus"].AsVector3();
            Input.ActionRelease("move_forward");
            AssertThat(new Vector2(mech.GlobalPosition.X - start.X, mech.GlobalPosition.Z - start.Z).Length()).IsLess(0.2f);
            AssertThat(mech.ShotsFired).IsEqual(shots);

            // Pan: W moved the focus "up" the screen (−Z at yaw 0) instead of the mech.
            AssertThat(focusAfterW.Z).IsLess(start.Z - 5f);

            // Zoom clamps.
            for (int i = 0; i < 30; i++) cvNode.Call("zoom_by", 0.85f);
            AssertThat(State(root)["distance"].AsSingle()).IsEqual(40f);
            for (int i = 0; i < 30; i++) cvNode.Call("zoom_by", 1.18f);
            AssertThat(State(root)["distance"].AsSingle()).IsEqual(260f);

            // Rotate 90° (smoothed).
            runner.SimulateKeyPressed(Key.Q);
            for (int i = 0; i < 90; i++) await PhysicsFrames(root, 1);
            AssertThat(Mathf.RadToDeg(State(root)["yaw"].AsSingle())).IsEqualApprox(90f, 1f);

            // Far zoom with a swarm: heatmap, no icons.
            var fob = Bootstrap.Services.Get<FobSim>();
            var swarmAt = fob.Position + new Vector3(0, 0, -70);
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), swarmAt, 300, 10f);
            cvNode.Set("focus", swarmAt);
            await PhysicsFrames(root, 20);
            AssertThat(State(root)["heatmap_visible"].AsBool()).IsTrue();
            AssertThat(State(root)["icons_visible"].AsBool()).IsFalse();
            AssertThat(overlay.HeatmapTotal).IsGreater(200);

            // Near zoom: one icon per enemy.
            for (int i = 0; i < 30; i++) cvNode.Call("zoom_by", 0.85f);
            await PhysicsFrames(root, 5);
            AssertThat(State(root)["icons_visible"].AsBool()).IsTrue();
            AssertThat(overlay.IconCount).IsEqual(enemies.Count);
            enemies.Clear();

            // Route arrows; they change when a wall goes up.
            AssertThat(overlay.ArrowCount).IsGreater(50);
            int gen = overlay.ArrowGeneration;
            var build = Bootstrap.Services.Get<BuildService>();
            Bootstrap.Services.Get<TeamPoints>().Award(5000, PointsReason.Debug, 1);
            var zone = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().BuildZones[0];
            int bar = build.Buildables.IndexOf("emplacement.barricade");
            int ac = build.Buildables.IndexOf("emplacement.autocannon");
            for (float x = zone.Position.X + 4; x < zone.End.X - 4; x += 8)
            {
                var p = build.Preview(bar, new Vector3(x, 0, zone.Position.Y + 3), 1);
                if (p.Ok) build.Build(bar, p.AnchorI, p.AnchorJ, 1, 1);
            }
            var pa = build.Preview(ac, new Vector3(zone.GetCenter().X, 0, zone.GetCenter().Y + 6), 0);
            AssertThat(pa.Ok).IsTrue();
            build.Build(ac, pa.AnchorI, pa.AnchorJ, 0, 1);
            for (int i = 0; i < 300 && overlay.ArrowGeneration == gen; i++) await PhysicsFrames(root, 1);
            AssertThat(overlay.ArrowGeneration).IsNotEqual(gen);
            await PhysicsFrames(root, 200); // the Autocannon deploys
            await PhysicsFrames(root, 3);
            AssertThat(overlay.RingCount).IsGreaterEqual(2); // the FOB turret + the Autocannon

            // HUD: markers, tag, AP; the mech panels are hidden.
            var hud = (Godot.Collections.Dictionary)root.GetNode("CommandViewHud").Get("state");
            AssertThat(hud["visible"].AsBool()).IsTrue();
            AssertThat(hud["cv_tag"].AsString()).Contains("COMMAND VIEW");
            AssertThat(hud["fob"].AsBool() || hud["players"].AsInt32() >= 0).IsTrue();
            AssertThat(root.GetNode<Control>("Hud/Status").Visible).IsFalse();

            // Exit restores the mech camera and HUD.
            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 3);
            AssertThat(Bootstrap.CommandViewActive).IsFalse();
            AssertThat(root.GetViewport().GetCamera3D()).IsEqual(mechCam);
            AssertThat(root.GetNode<Control>("Hud/Status").Visible).IsTrue();
            AssertThat(overlay.Visible).IsFalse();
        }
        finally
        {
            Input.ActionRelease("move_forward");
            Input.ActionRelease("fire_left");
            Bootstrap.CommandViewActive = false;
            enemies.Clear();
            Bootstrap.ResetMissionState();
        }
    }
}
