namespace Bulwark.Sim.Flow;

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Sim.World;

/// <summary>
/// Owns the current map's cost field and keeps the published flow field up to date (ARCHITECTURE §5).
/// A recompute composes the cost on the main thread, solves on a worker (<see cref="Task.Run(Action)"/>)
/// into the back snapshot, and the next <see cref="SimTick"/> after it finishes swaps it in
/// (<see cref="SimWorld.SetFlowField"/>). Enemies keep using the old field until then. Requests made while a
/// solve is running are coalesced into one follow-up solve. Host-side only.
/// </summary>
public sealed class FlowFieldService : ISimTickable
{
    /// <summary>Before EnemySim (−400) so a finished solve is used the same tick.</summary>
    public const int TickOrder = -450;

    /// <summary>Small size class clearance: props are eroded by the Skitter radius.</summary>
    public const float SmallClearance = 0.8f;

    private readonly SimWorld _world;
    private CostField? _cost;
    private FlowSolver? _solver;
    private FlowFieldSnapshot? _front, _back;
    private float _goalX, _goalZ, _goalRadius;
    private Task? _task;
    private bool _dirty;
    private int _generation;

    public FlowFieldService(SimWorld world) => _world = world ?? throw new ArgumentNullException(nameof(world));

    public CostField? Cost => _cost;

    /// <summary>The published field (also on <see cref="SimWorld.Flow"/>).</summary>
    public FlowFieldSnapshot? Current => _front;

    /// <summary>A solve is in flight or queued.</summary>
    public bool Pending => _task is not null || _dirty;

    public int Generation => _front?.Generation ?? 0;

    public int SolveCount { get; private set; }

    /// <summary>Wall time of the last solve on the worker, ms.</summary>
    public double LastSolveMs { get; private set; }

    /// <summary>Request → swap latency of the last published solve, ms (includes waiting for the tick).</summary>
    public double LastLatencyMs { get; private set; }

    /// <summary>Managed thread id the last solve ran on (tests: must differ from the sim thread).</summary>
    public int LastSolveThreadId { get; private set; }

    /// <summary>Starts using a new map: <paramref name="cost"/> becomes the owned cost field and the first
    /// solve starts asynchronously. The published field is cleared until it finishes.</summary>
    public void SetMap(CostField cost, float goalX, float goalZ, float goalRadius)
    {
        DiscardInFlight();
        _cost = cost ?? throw new ArgumentNullException(nameof(cost));
        _goalX = goalX;
        _goalZ = goalZ;
        _goalRadius = goalRadius;
        _solver = new FlowSolver(cost.Grid);
        _front = null;
        _back = new FlowFieldSnapshot(cost.Grid) { StaticTop = cost.StaticTop };
        _world.SetFlowField(null);
        RequestRecompute();
    }

    public void ClearMap()
    {
        DiscardInFlight();
        _cost = null;
        _solver = null;
        _front = _back = null;
        _world.SetFlowField(null);
    }

    /// <summary>Adds/replaces a blocker and recomputes (F3.4 emplacements, the F8 debug wall).</summary>
    public void SetBlocker(int id, int[] cells, float breachCost = CostField.DefaultBreachCost)
    {
        if (_cost is null) throw new InvalidOperationException("no map");
        _cost.SetBlocker(id, cells, breachCost);
        RequestRecompute();
    }

    public bool RemoveBlocker(int id)
    {
        if (_cost is null || !_cost.RemoveBlocker(id)) return false;
        RequestRecompute();
        return true;
    }

    public void RequestRecompute()
    {
        if (_cost is null) return;
        if (_task is not null) { _dirty = true; return; }
        Start();
    }

    public void SimTick(long tick, float dt) => TrySwap();

    /// <summary>Blocks until every requested solve has been published (tests, map loading screens).</summary>
    public void WaitForPending()
    {
        while (_task is not null)
        {
            _task.Wait();
            TrySwap();
        }
    }

    private void Start()
    {
        var cost = _cost!;
        var solver = _solver!;
        var target = _back!;
        cost.ComposeInto(solver.Slowness, target.Kind); // main thread: the cost field is not shared
        float gx = _goalX, gz = _goalZ, gr = _goalRadius;
        int gen = ++_generation;
        long requested = Stopwatch.GetTimestamp();
        _task = Task.Run(() =>
        {
            LastSolveThreadId = Environment.CurrentManagedThreadId;
            long t0 = Stopwatch.GetTimestamp();
            solver.Solve(target, gx, gz, gr);
            target.Generation = gen;
            LastSolveMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        });
        _requestedAt = requested;
    }

    private long _requestedAt;

    private void TrySwap()
    {
        if (_task is null || !_task.IsCompleted) return;
        var task = _task;
        _task = null;
        task.GetAwaiter().GetResult(); // rethrows solver exceptions on the sim thread
        (_front, _back) = (_back, _front ?? new FlowFieldSnapshot(_cost!.Grid) { StaticTop = _cost!.StaticTop });
        SolveCount++;
        LastLatencyMs = Stopwatch.GetElapsedTime(_requestedAt).TotalMilliseconds;
        _world.SetFlowField(_front);
        if (_dirty)
        {
            _dirty = false;
            Start();
        }
    }

    private void DiscardInFlight()
    {
        try { _task?.Wait(); }
        catch (AggregateException) { /* the map is being replaced; drop the failed solve */ }
        _task = null;
        _dirty = false;
    }
}
