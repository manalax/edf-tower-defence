namespace Bulwark.Tests.Sim.Flow;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.3 in-engine on the greybox: the field builds off-thread, enemies route around every prop to
/// the FOB without entering solid cells, the F8 wall re-routes them, and F4 draws the field.</summary>
[TestSuite]
[RequireGodotRuntime]
public class FlowFieldSandboxTest
{
    private const float Dt = 1f / 30f;

    private static async Task<(Node Root, SimWorld World, FlowFieldService Flow)> Load(ISceneRunner runner)
    {
        var (root, _) = Find(runner);
        var world = Bootstrap.Services.Get<SimWorld>();
        var flow = Bootstrap.Services.Get<FlowFieldService>();
        for (int k = 0; k < 120 && world.Flow is null; k++) await PhysicsFrames(root, 1); // ≤ 2 s
        return (root, world, flow);
    }

    /// <summary>Runs a private EnemySim over the live greybox world until all arrive; counts solid ticks.</summary>
    private static (int Arrived, int SolidTicks, int Ticks) Run(SimWorld world, EnemySim template, Vector3 from, int count, float scatter, int maxTicks)
    {
        var sim = new EnemySim(template.Types, world, null, 1024);
        sim.SpawnBurst(template.Types.TypeIdOf("enemy.skitter"), from, count, scatter);
        int solid = 0, t = 0;
        for (; t < maxTicks && sim.AtGoalCount < sim.Count; t++)
        {
            sim.Step(Dt);
            var f = world.Flow!;
            for (int i = 0; i < sim.Count; i++)
            {
                var p = sim.Position[sim.ActiveSlot(i)];
                if (f.IsSolidAt(p.X, p.Z)) solid++;
            }
        }
        return (sim.AtGoalCount, solid, t);
    }

    [TestCase(Timeout = 120000)]
    public async Task EnemiesRouteAroundPropsToTheFob()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, world, flow) = await Load(runner);
        AssertThat(world.Flow).IsNotNull();
        AssertThat(flow.LastSolveThreadId).IsNotEqual(System.Environment.CurrentManagedThreadId);
        AssertThat(flow.LastSolveMs).IsLess(200.0);

        // Every prop centre is solid; the spawn point reaches the FOB.
        int props = 0;
        foreach (var node in root.GetTree().GetNodesInGroup("static_obstacles"))
        {
            var p = ((Node3D)node).GlobalPosition;
            AssertThat(world.Flow!.IsSolidAt(p.X, p.Z)).OverrideFailureMessage($"prop {node.Name} at {p} not solid").IsTrue();
            props++;
        }
        AssertThat(props).IsEqual(10);
        var spawn = world.SpawnPoints[0];
        AssertThat(float.IsFinite(world.Flow!.Distance[world.Flow.Grid.IndexOf(spawn.X, spawn.Z)])).IsTrue();

        var (arrived, solid, ticks) = Run(world, Bootstrap.Services.Get<EnemySim>(), spawn, 100, 12f, 30 * 90);
        AssertThat(arrived).OverrideFailureMessage($"{arrived}/100 arrived in {ticks} ticks").IsEqual(100);
        AssertThat(solid).IsEqual(0);
    }

    [TestCase(Timeout = 120000)]
    public async Task DebugWallRecomputesOffThreadAndReroutes()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, world, flow) = await Load(runner);
        int gen = flow.Generation;
        var before = world.Flow!;

        root.GetNode<Bootstrap>("/root/Bootstrap").SendDebugFlowWall(); // what the F8 key does
        for (int k = 0; k < 120 && flow.Generation == gen; k++) await PhysicsFrames(root, 1);
        AssertThat(flow.Generation).IsEqual(gen + 1);
        AssertThat(world.Flow).IsNotSame(before);
        AssertThat(flow.LastSolveThreadId).IsNotEqual(System.Environment.CurrentManagedThreadId);
        var wallCell = world.Flow!.Grid.IndexOf(0, FlowCommands.WallZ);
        AssertThat(world.Flow.Kind[wallCell]).IsEqual(CellKind.Blocker);

        // Enemies released just south of the wall go around it (open detour), never through it.
        var (arrived, solid, _) = Run(world, Bootstrap.Services.Get<EnemySim>(), new Vector3(0, 0, -80), 40, 6f, 30 * 60);
        AssertThat(arrived).IsEqual(40);
        AssertThat(solid).IsEqual(0);

        // Toggle off again.
        root.GetNode<Bootstrap>("/root/Bootstrap").SendDebugFlowWall();
        for (int k = 0; k < 120 && flow.Generation == gen + 1; k++) await PhysicsFrames(root, 1);
        AssertThat(world.Flow!.Kind[wallCell]).IsEqual(CellKind.Free);
    }

    [TestCase(Timeout = 60000)]
    public async Task F4CyclesTheDebugDraw()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _, _) = await Load(runner);
        var draw = root.GetNode<FlowFieldDebugDraw>("FlowFieldDebugDraw");
        AssertThat(draw.Mode).IsEqual(FlowDebugMode.Off);
        foreach (var expected in new[] { FlowDebugMode.Arrows, FlowDebugMode.Heatmap })
        {
            runner.SimulateKeyPressed(Key.F4);
            await runner.SimulateFrames(3);
            runner.SimulateKeyRelease(Key.F4);
            await runner.SimulateFrames(2);
            AssertThat(draw.Mode).IsEqual(expected);
            AssertThat(draw.InstanceCount).IsGreater(500);
        }
        runner.SimulateKeyPressed(Key.F4);
        await runner.SimulateFrames(3);
        AssertThat(draw.Mode).IsEqual(FlowDebugMode.Off);
        AssertThat(draw.InstanceCount).IsEqual(0);
    }
}
