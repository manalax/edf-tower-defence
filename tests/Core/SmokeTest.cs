namespace Bulwark.Tests.Core;

using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F0.1 smoke tests: prove the test toolchain runs, with and without the Godot runtime.</summary>
[TestSuite]
public class SmokeTest
{
    [TestCase]
    public void PureCSharpTestRuns() => AssertThat(1 + 1).IsEqual(2);

    [TestCase]
    [RequireGodotRuntime]
    public void GodotRuntimeTestRuns()
    {
        var node = new Godot.Node3D();
        AssertThat(node).IsNotNull();
        node.Free();
    }
}
