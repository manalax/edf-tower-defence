namespace Bulwark.Tests.Core;

using System.Threading.Tasks;
using Bulwark.Core;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F0.5: the overlay toggles with F3 and shows engine stats plus stats registered by systems.</summary>
[TestSuite]
[RequireGodotRuntime]
public class DebugOverlayTest
{
    [TestCase]
    public async Task F3TogglesOverlayAndShowsRegisteredStats()
    {
        var runner = ISceneRunner.Load("res://scenes/main.tscn", autoFree: true);
        await runner.SimulateFrames(2);
        var root = ((Node)runner.Scene()).GetTree().Root;
        var overlay = root.GetNodeOrNull<CanvasLayer>("DebugOverlay");
        var bootstrap = root.GetNodeOrNull<Bootstrap>("Bootstrap");
        AssertThat(overlay).IsNotNull();
        AssertThat(bootstrap).IsNotNull();

        // A system registers a stat from C#, and GDScript-side code from the overlay's API.
        var stat = Bootstrap.Services.Get<DebugStats>().GetOrAdd("TestSystem", "widgets");
        stat.Value = 42;
        bootstrap!.SetDebugValue("TestGlue", "gizmos", 7);

        AssertThat(overlay!.Visible).IsFalse();
        runner.SimulateKeyPressed(Key.F3);
        await runner.AwaitInputProcessed();
        AssertThat(overlay.Visible).IsTrue();

        string text = overlay.Call("get_text").AsString();
        AssertThat(text).Contains("FPS");
        AssertThat(text).Contains("[Sim]");
        AssertThat(text).Contains("ms/frame avg");
        AssertThat(text).Contains("[TestSystem]");
        AssertThat(text).Contains("widgets");
        AssertThat(text).Contains("42");
        AssertThat(text).Contains("gizmos");

        runner.SimulateKeyPressed(Key.F3);
        await runner.AwaitInputProcessed();
        AssertThat(overlay.Visible).IsFalse();

        Bootstrap.Services.Get<DebugStats>().RemoveCategory("TestSystem");
        Bootstrap.Services.Get<DebugStats>().RemoveCategory("TestGlue");
    }
}
