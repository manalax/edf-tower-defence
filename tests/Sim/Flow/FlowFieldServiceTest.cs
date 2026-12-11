namespace Bulwark.Tests.Sim.Flow;

using System;
using System.Threading;
using Bulwark.Sim.Flow;
using Bulwark.Sim.World;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F2.3: worker-thread solve, main-thread swap, request coalescing.</summary>
[TestSuite]
public class FlowFieldServiceTest
{
    private static (SimWorld World, FlowFieldService Flow) Make()
    {
        var world = new SimWorld();
        var flow = new FlowFieldService(world);
        var cost = new CostField(new FlowGrid(-200, -200, 2, 200, 200));
        cost.RasterizeCircle(0, 0, 20, 0.8f);
        flow.SetMap(cost, 0, 150, 10f);
        return (world, flow);
    }

    private static void SpinUntilSolved(FlowFieldService flow)
    {
        for (int k = 0; k < 2000 && flow.Current is null || k < 2000 && flow.Pending; k++)
        {
            Thread.Sleep(2);
            flow.SimTick(0, 1f / 30f);
        }
    }

    [TestCase]
    public void SolvesOffThreadAndPublishesOnlyOnTick()
    {
        var (world, flow) = Make();
        AssertThat(flow.Current).IsNull();
        AssertThat(world.Flow).IsNull();
        // Wait for the worker without ticking: nothing is published yet.
        for (int k = 0; k < 500 && flow.LastSolveMs == 0; k++) Thread.Sleep(2);
        Thread.Sleep(20);
        AssertThat(world.Flow).IsNull();
        flow.SimTick(0, 1f / 30f);
        AssertThat(world.Flow).IsNotNull();
        AssertThat(world.Flow).IsSame(flow.Current);
        AssertThat(flow.LastSolveThreadId).IsNotEqual(Environment.CurrentManagedThreadId);
        AssertThat(flow.Generation).IsEqual(1);
    }

    [TestCase]
    public void RequestsDuringASolveAreCoalesced()
    {
        var (_, flow) = Make();
        flow.SetBlocker(5, new[] { 10, 11, 12 });
        flow.SetBlocker(6, new[] { 20 });
        flow.RemoveBlocker(5);
        SpinUntilSolved(flow);
        flow.WaitForPending();
        // First solve (map load) + at most one coalesced follow-up for the three edits.
        AssertThat(flow.SolveCount).IsEqual(2);
        AssertThat(flow.Current!.Kind[20]).IsEqual(CellKind.Blocker);
        AssertThat(flow.Current!.Kind[11]).IsEqual(CellKind.Free);
    }

    [TestCase]
    public void OldFieldStaysPublishedUntilTheSwap()
    {
        var (world, flow) = Make();
        flow.WaitForPending();
        var first = world.Flow;
        flow.SetBlocker(1, new[] { 30 });
        AssertThat(world.Flow).IsSame(first); // in flight: still the old field
        flow.WaitForPending();
        AssertThat(world.Flow).IsNotSame(first);
        AssertThat(flow.Generation).IsEqual(2);
        AssertThat(world.Flow!.Kind[30]).IsEqual(CellKind.Blocker);
    }

    [TestCase]
    public void ClearMapUnpublishes()
    {
        var (world, flow) = Make();
        flow.WaitForPending();
        flow.ClearMap();
        AssertThat(world.Flow).IsNull();
        AssertThat(flow.Cost).IsNull();
    }
}
