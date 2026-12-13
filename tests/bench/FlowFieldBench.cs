namespace Bulwark.Tests.Bench;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Flow;
using Godot;

/// <summary>
/// Benchmark (F2.3, ARCHITECTURE §4.4: flow-field recompute off the main thread, ≤ 50 ms total latency).
/// On the greybox (256×256 cells), repeatedly toggles the F8 test wall and records worker solve time and
/// request → swap latency (the swap happens on the next 30 Hz sim tick, so latency includes up to one tick of
/// waiting). Exits 1 if the median latency exceeds 50 ms.
///   godot --headless --path . res://tests/bench/flow_field.tscn [-- --runs=N]
/// Use the optimized build (CLAUDE.md).
/// </summary>
public partial class FlowFieldBench : Node
{
    [Export] public int Runs { get; set; } = 20;

    private FlowFieldService _flow = null!;
    private readonly List<double> _solve = new(), _latency = new();
    private int _requested;
    private int _lastGen;

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--runs=") && int.TryParse(arg["--runs=".Length..], out int r)) Runs = r;
        _flow = Bootstrap.Services.Get<FlowFieldService>();
    }

    public override void _Process(double delta)
    {
        if (_flow.Current is null || _flow.Pending) return;
        if (_requested == 0)
        {
            GD.Print($"BENCH flow_field: grid {_flow.Cost!.Grid.Width}x{_flow.Cost.Grid.Depth} cells, map-load solve {_flow.LastSolveMs:0.0} ms, reachable {_flow.Current.ReachableCells}");
        }
        else if (_flow.Generation != _lastGen)
        {
            _solve.Add(_flow.LastSolveMs);
            _latency.Add(_flow.LastLatencyMs);
        }
        if (_solve.Count >= Runs)
        {
            Report();
            return;
        }
        _lastGen = _flow.Generation;
        FlowCommands.ToggleWall(_flow);
        _requested++;
    }

    private void Report()
    {
        double Median(List<double> v) => v.OrderBy(x => x).ElementAt(v.Count / 2);
        bool optimized = typeof(FlowSolver).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
            is not [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];
        double medLatency = Median(_latency);
        bool pass = medLatency <= 50.0;
        GD.Print($"BENCH   solve ms (worker) median={Median(_solve):0.0} max={_solve.Max():0.0} | latency request->swap ms median={medLatency:0.0} max={_latency.Max():0.0} runs={_solve.Count}");
        GD.Print($"BENCH   solve thread {_flow.LastSolveThreadId} vs main {System.Environment.CurrentManagedThreadId} -> {(pass ? "PASS" : "FAIL")} (median latency <= 50 ms) build={(optimized ? "optimized" : "DEBUG")}");
        GetTree().Quit(pass ? 0 : 1);
    }
}
