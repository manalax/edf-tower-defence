namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Mech;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F1.3: instant 3P/1P switching and no third-person clipping into terrain or obstacles.</summary>
[TestSuite]
[RequireGodotRuntime]
public class MechCameraTest
{
    private const uint WorldMask = MechController.LayerTerrain | MechController.LayerStaticWorld;

    private static async Task<(MechController Mech, LocalMechInput Input, MechCameraRig Rig)> Setup(ISceneRunner runner)
    {
        var (root, mech) = Find(runner);
        await PhysicsFrames(root, 2);
        return (mech, root.GetNode<LocalMechInput>("LocalMechInput"), root.GetNode<MechCameraRig>("CameraRig"));
    }

    [TestCase]
    public async Task ToggleIsInstant()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (mech, _, rig) = await Setup(runner);
        await PlaceOnTerrain(mech, HeightField(), 0f, 70f, 0f);
        AssertThat(rig.Mode).IsEqual(MechCameraMode.ThirdPerson);

        rig.Toggle(); // no frame in between
        var head = mech.HeadCamera!.GlobalPosition;
        AssertThat(rig.Mode).IsEqual(MechCameraMode.FirstPerson);
        AssertThat(rig.Camera.GlobalPosition.DistanceTo(head)).IsLess(0.05f);
        AssertThat(rig.Camera.Fov).IsEqual(rig.FirstPersonFov);
        AssertThat(rig.Camera.CullMask & MechCameraRig.OwnMechFirstPersonHiddenLayer).IsEqual(0u);

        runner.SimulateKeyPressed(Key.V); // the camera_toggle action
        await runner.AwaitInputProcessed();
        AssertThat(rig.Mode).IsEqual(MechCameraMode.ThirdPerson);
        AssertThat(rig.Camera.GlobalPosition.DistanceTo(head)).IsGreater(3f);
        AssertThat(rig.Camera.Fov).IsEqual(rig.ThirdPersonFov);
    }

    [TestCase]
    public async Task ThirdPersonDoesNotClipIntoHillside()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (mech, input, rig) = await Setup(runner);
        var hf = HeightField();
        // Near the south wall, facing north; looking fully up swings the boom down into the rising slope behind.
        await PlaceOnTerrain(mech, hf, 30f, 140f, 0f);
        foreach (float pitchDeg in new[] { 60f, 30f, 0f, -30f, -60f })
        {
            input.Aim.Reset(0f, MechMovementStats.Deg(pitchDeg));
            rig.UpdateCamera();
            AssertCameraClear(rig, hf, $"pitch {pitchDeg}");
        }
    }

    [TestCase]
    public async Task ThirdPersonDoesNotClipIntoObstacle()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (mech, input, rig) = await Setup(runner);
        var hf = HeightField();
        // Back to the FOB bunker (spans z ≈ 103..117): the boom points +Z straight into it.
        await PlaceOnTerrain(mech, hf, 0f, 100f, 0f);
        input.Aim.Reset(0f, 0f);
        rig.UpdateCamera();
        AssertCameraClear(rig, hf, "bunker");
        AssertThat(rig.Camera.GlobalPosition.Z).IsLess(103f);
        AssertThat(rig.Camera.GlobalPosition.DistanceTo(rig.LastPivot)).IsLess(rig.Distance - 1f); // pulled in
    }

    private static void AssertCameraClear(MechCameraRig rig, Bulwark.Sim.World.HeightField hf, string label)
    {
        var cam = rig.Camera.GlobalPosition;
        AssertThat(cam.Y - hf.Sample(cam.X, cam.Z)).OverrideFailureMessage($"{label}: camera below terrain at {cam}").IsGreater(0.2f);

        var space = rig.GetWorld3D().DirectSpaceState;
        var ray = PhysicsRayQueryParameters3D.Create(rig.LastPivot, cam, WorldMask);
        AssertThat(space.IntersectRay(ray).Count).OverrideFailureMessage($"{label}: geometry between pivot and camera").IsEqual(0);

        var point = new PhysicsPointQueryParameters3D { Position = cam, CollisionMask = MechController.LayerStaticWorld };
        AssertThat(space.IntersectPoint(point).Count).OverrideFailureMessage($"{label}: camera inside an obstacle").IsEqual(0);
    }
}
