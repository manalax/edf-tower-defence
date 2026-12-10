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
