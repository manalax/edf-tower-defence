namespace Bulwark.Tests.Mech;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F1.1: keyboard and gamepad drive the same move/aim intent (no physical pad needed).</summary>
[TestSuite]
[RequireGodotRuntime]
public class LocalMechInputTest
{
    [TestCase]
    public async Task KeyboardActionsProduceMoveIntent()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);

        runner.SimulateKeyPress(Key.W);
        runner.SimulateKeyPress(Key.D);
        await runner.AwaitInputProcessed();
        var cmd = input.SampleCommand(1);
        runner.SimulateKeyRelease(Key.W);
        runner.SimulateKeyRelease(Key.D);
        await runner.AwaitInputProcessed();

        AssertThat(cmd.MoveForward).IsGreater(0.7f);
        AssertThat(cmd.MoveX).IsGreater(0.7f);
        AssertThat(cmd.MoveX * cmd.MoveX + cmd.MoveForward * cmd.MoveForward).IsLessEqual(1.0001f);

        runner.SimulateKeyPressed(Key.Space);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.Jump);
        AssertThat(input.SampleCommand(3).Buttons).IsEqual(MechButtons.None); // latched once
    }

    [TestCase]
    public async Task GamepadSticksProduceMoveAndAim()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);
        float startYaw = input.Aim.Yaw;

        Stick(JoyAxis.LeftY, -1f);  // push forward
        Stick(JoyAxis.RightX, 1f);  // look right
        await runner.SimulateFrames(10);
        var cmd = input.SampleCommand(1);
        Stick(JoyAxis.LeftY, 0f);
        Stick(JoyAxis.RightX, 0f);

        AssertThat(cmd.MoveForward).IsGreater(0.95f);
        AssertThat(MechMotor.AngleDelta(startYaw, input.Aim.Yaw)).IsLess(-0.01f); // looking right = yaw decreases
        AssertThat(MechMotor.AngleDelta(mech.BodyYaw, input.Aim.Yaw) >= -mech.Stats.MaxAimLead - 1e-4f).IsTrue();

        // Device events reach nodes through the viewport (headless ParseInputEvent only updates action state).
        var viewport = root.GetViewport();
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 0 });
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.Jump);
    }

    [TestCase]
    public async Task BoostIsHeldAndQuickBoostIsSentOnce()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);

        runner.SimulateKeyPress(Key.Shift);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(1).Buttons).IsEqual(MechButtons.Boost);
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.Boost); // held → every tick
        runner.SimulateKeyRelease(Key.Shift);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(3).Buttons).IsEqual(MechButtons.None);

        runner.SimulateKeyPressed(Key.Q);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(4).Buttons).IsEqual(MechButtons.QuickBoost);
        AssertThat(input.SampleCommand(5).Buttons).IsEqual(MechButtons.None); // latched once

        // Gamepad: LB = boost (held), B = quick boost.
        var viewport = root.GetViewport();
        var lb = new InputEventJoypadButton { ButtonIndex = JoyButton.LeftShoulder, Pressed = true, Device = 0 };
        Input.ParseInputEvent(lb); // action state for the held check
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 0 });
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = false, Device = 0 });
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(6).Buttons).IsEqual(MechButtons.Boost | MechButtons.QuickBoost);
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.LeftShoulder, Pressed = false, Device = 0 });
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(7).Buttons).IsEqual(MechButtons.None);
    }

    [TestCase]
    public async Task MouseAndTriggersFireTheArms()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        input.CaptureMouseOnClick = false;
        await PhysicsFrames(root, 2);

        runner.SimulateMouseButtonPress(MouseButton.Right);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(1).Buttons).IsEqual(MechButtons.FireRight); // held → every tick
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.FireRight);
        runner.SimulateMouseButtonRelease(MouseButton.Right);
        runner.SimulateMouseButtonPress(MouseButton.Left);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(3).Buttons).IsEqual(MechButtons.FireLeft);
        runner.SimulateMouseButtonRelease(MouseButton.Left);
        await runner.AwaitInputProcessed();

        Stick(JoyAxis.TriggerRight, 1f);
        Stick(JoyAxis.TriggerLeft, 1f);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(4).Buttons).IsEqual(MechButtons.FireRight | MechButtons.FireLeft);
        Stick(JoyAxis.TriggerRight, 0f);
        Stick(JoyAxis.TriggerLeft, 0f);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(5).Buttons).IsEqual(MechButtons.None);
    }

    [TestCase]
    public async Task TabAndR3CycleLockOnce()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);

        runner.SimulateKeyPressed(Key.Tab);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(1).Buttons).IsEqual(MechButtons.CycleLock);
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.None);

        var viewport = root.GetViewport();
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.RightStick, Pressed = true, Device = 0 });
        viewport.PushInput(new InputEventJoypadButton { ButtonIndex = JoyButton.RightStick, Pressed = false, Device = 0 });
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(3).Buttons).IsEqual(MechButtons.CycleLock);
    }

    [TestCase]
    public async Task ShoulderFireAndReloadAreSentOnce()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);

        runner.SimulateKeyPressed(Key.F);
        runner.SimulateKeyPressed(Key.R);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(1).Buttons).IsEqual(MechButtons.FireShoulder | MechButtons.Reload);
        AssertThat(input.SampleCommand(2).Buttons).IsEqual(MechButtons.None);

        var viewport = root.GetViewport();
        foreach (var b in new[] { JoyButton.RightShoulder, JoyButton.X })
        {
            viewport.PushInput(new InputEventJoypadButton { ButtonIndex = b, Pressed = true, Device = 0 });
            viewport.PushInput(new InputEventJoypadButton { ButtonIndex = b, Pressed = false, Device = 0 });
        }
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(3).Buttons).IsEqual(MechButtons.FireShoulder | MechButtons.Reload);
    }

    [TestCase]
    public async Task TheClickThatCapturesTheMouseDoesNotFire()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = TakeOver(root);
        await PhysicsFrames(root, 2);
        Input.MouseMode = Input.MouseModeEnum.Visible;

        runner.SimulateMouseButtonPress(MouseButton.Right);
        await runner.AwaitInputProcessed();
        AssertThat(input.SampleCommand(1).Buttons & MechButtons.FireRight).IsEqual(MechButtons.None);
        runner.SimulateMouseButtonRelease(MouseButton.Right);
        await runner.AwaitInputProcessed();
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    [TestCase]
    public async Task AimPointLiesOnTheCameraCentreRay()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        var input = root.GetNode<LocalMechInput>("LocalMechInput");
        var rig = root.GetNode<MechCameraRig>("CameraRig");
        input.Aim.Reset(0f, MechMovementStats.Deg(-10f)); // look slightly down at the ground ahead
        await runner.SimulateFrames(3);

        AssertThat(input.AimPoint.HasValue).IsTrue();
        var cam = rig.Camera.GlobalTransform;
        var toPoint = (input.AimPoint!.Value - cam.Origin).Normalized();
        AssertThat(toPoint.Dot(-cam.Basis.Z)).IsGreater(0.9999f);
        AssertThat(input.SampleCommand(1).AimPoint == input.AimPoint.Value).IsTrue();
    }

    /// <summary>Stops the game's own per-tick sampling so only the test consumes latched presses.</summary>
    private static LocalMechInput TakeOver(Node root)
    {
        var input = root.GetNode<LocalMechInput>("LocalMechInput");
        Bootstrap.Services.Get<GameClock>().Unregister(input);
        return input;
    }

    private static void Stick(JoyAxis axis, float value) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Axis = axis, AxisValue = value, Device = 0 });
}
