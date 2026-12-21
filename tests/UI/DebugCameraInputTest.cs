namespace Bulwark.Tests.UI;

using System.Threading.Tasks;
using Bulwark.Tests.CommandView;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>
/// Playtest bug: the greybox map's free-fly DebugCamera reacted to right-mouse releases while the mech
/// camera was active, so releasing RMB (fire right arm) un-captured the mouse. It must ignore input when not current.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class DebugCameraInputTest
{
    [TestCase(Timeout = 60000)]
    public async Task InactiveDebugCameraIgnoresRightMouse()
    {
        var runner = ISceneRunner.Load("res://scenes/main.tscn", autoFree: true);
        var scene = (Node)runner.Scene();
        await CvBuildTest.ProcessFrames(scene, 3);
        var cam = (Camera3D)scene.FindChild("DebugCamera", true, false)!;
        AssertThat(cam.Current).IsFalse(); // the mech camera took over

        cam.Call("_unhandled_input", new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
        AssertThat(cam.Get("_looking").AsBool()).IsFalse();
        cam.Call("_unhandled_input", new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false });
        AssertThat(cam.Get("_looking").AsBool()).IsFalse();
    }
}
