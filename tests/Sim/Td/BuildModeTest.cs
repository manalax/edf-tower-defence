namespace Bulwark.Tests.Sim.Td;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F3.3 in-engine: the temporary build mode on the greybox: ghost valid inside the zone, placing spends
/// points and builds a block without firing, overlaps and out-of-zone spots are refused with a reason.</summary>
[TestSuite]
[RequireGodotRuntime]
public class BuildModeTest
{
    private static Godot.Collections.Dictionary State(Node root) => (Godot.Collections.Dictionary)root.GetNode("BuildMode").Get("state");

    [TestCase(Timeout = 120000)]
    public async Task GhostPlaceOverlapAndOutsideZone()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var input = root.GetNode<LocalMechInput>("LocalMechInput");
        var build = Bootstrap.Services.Get<BuildService>();
        var points = Bootstrap.Services.Get<TeamPoints>();
        var hf = HeightField();
        try
        {
            for (int i = 0; i < 120 && build.Grid is null; i++) await PhysicsFrames(root, 1);
            AssertThat(build.Grid).IsNotNull();
            var zone = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().BuildZones[0];
            var c = zone.GetCenter();

            // Stand in the zone's back half, facing −Z, looking down at the ground ~10 m ahead.
            await PlaceOnTerrain(mech, hf, c.X, c.Y + 12f, 0f);
            input.Aim.Reset(0f, -0.45f);
            await PhysicsFrames(root, 10);
            AssertThat(root.GetNode<BuildZoneView>("BuildZoneView").ZoneCount).IsEqual(1);

            runner.SimulateKeyPressed(Godot.Key.B);
            runner.SimulateKeyPressed(Godot.Key.Key1); // the 2×2 Autocannon (sorted before the Barricade)
            await PhysicsFrames(root, 5);
            var st = State(root);
            AssertThat(st["active"].AsBool()).IsTrue();
            AssertThat((bool)root.GetNode<Bootstrap>("/root/Bootstrap").IsBuildModeActive()).IsTrue();
            AssertThat(st["valid"].AsBool()).OverrideFailureMessage($"reason: {st["reason"]}").IsTrue();

            // Place: points drop by 300, a block appears, the mech doesn't fire while LMB/fire is held.
            long shots = mech.ShotsFired;
            Input.ActionPress("fire_left");
            AssertThat(root.GetNode("BuildMode").Call("try_place").AsBool()).IsTrue();
            await PhysicsFrames(root, 10);
            Input.ActionRelease("fire_left");
            AssertThat(points.Balance).IsEqual(200);
            AssertThat(build.Grid!.Structures.Count).IsEqual(1);
            AssertThat(root.GetNode<EmplacementView>("EmplacementView").NodeCount).IsEqual(1);
            AssertThat(mech.ShotsFired).IsEqual(shots);

            // Same spot again: since F3.4 aiming at a structure shows its info (upgrade/sell) instead of a ghost,
            // and placing is refused (overlap is covered by the unit tests).
            await PhysicsFrames(root, 3);
            st = State(root);
            AssertThat(st["aimed_id"].AsInt32()).IsGreater(0);
            AssertThat(root.GetNode("BuildMode").Call("try_place").AsBool()).IsFalse();

            // East of the zone: outside.
            await PlaceOnTerrain(mech, hf, zone.End.X + 20f, c.Y, 0f);
            input.Aim.Reset(0f, -0.45f);
            await PhysicsFrames(root, 10);
            st = State(root);
            AssertThat(st["valid"].AsBool()).IsFalse();
            AssertThat(st["reason"].AsString()).IsEqual("Outside build zone");

            runner.SimulateKeyPressed(Godot.Key.B);
            await PhysicsFrames(root, 2);
            AssertThat(State(root)["active"].AsBool()).IsFalse();
            AssertThat(Bootstrap.BuildModeActive).IsFalse();
        }
        finally
        {
            Bootstrap.BuildModeActive = false;
            Bootstrap.ResetMissionState();
        }
    }
}
