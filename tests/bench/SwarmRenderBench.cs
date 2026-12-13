namespace Bulwark.Tests.Bench;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Benchmark (F2.2 AC: 2,000 animated enemies at 60 FPS). Windowed 1920×1080, vsync off, a fixed camera at
/// mech eye height looking across the approach at N (default 2,000) walking Skitters; arrivals are recycled
/// to the back of the field so the view stays full. Reports average FPS, the 1% low, draw calls, swarm sim
/// and render-update cost. Exits 1 unless avg ≥ 60 and 1% low ≥ 50.
///   godot --path . --resolution 1920x1080 res://tests/bench/swarm_render.tscn [-- --target=N] [--no-shadows]
///     [--vsync] [--no-vat] [--box] [--chunk=M]   (diagnostics: vsync at the display rate, plain material,
///                                               24-vertex box mesh, chunk size)
/// Use the optimized build and a cold machine (CLAUDE.md). Also prints GPU/CPU render times, frames > 20 ms,
/// bucket reallocations and GC counts.
/// </summary>
public partial class SwarmRenderBench : Node, ISimTickable
{
    [Export] public int Target { get; set; } = 2000;
    [Export] public float WarmupSeconds { get; set; } = 2f;
    [Export] public float Seconds { get; set; } = 10f;

    private EnemySim _enemies = null!;
    private SwarmRenderer _renderer = null!;
    private byte _type;
    private readonly Random _rng = new(7);
    private double _elapsed;
    private readonly double[] _frameMs = new double[100_000];
    private int _frames;
    private double _simSum, _renderSum;
    private long _drawCallsSum, _drawCallsMax;
    private bool _shadows = true;
    private bool _noVat;
    private bool _vsync;
    private bool _box;
    private float _chunk = SwarmRenderer.DefaultChunkSize;
    private int _reallocAtStart = -1;
    private int _gc0Start = -1, _gc1Start, _gc2Start;
    private double _renderMax, _simMax;
    private double _gpuSum, _gpuMax, _cpuRenderSum, _cpuRenderMax, _processMax;
    private int _timedFrames;
    private readonly System.Collections.Generic.List<string> _spikes = new();

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--target=") && int.TryParse(arg["--target=".Length..], out int t)) Target = t;
            if (arg == "--no-shadows") _shadows = false;
            if (arg == "--no-vat") _noVat = true;
            if (arg == "--vsync") _vsync = true;
            if (arg == "--box") _box = true;
            if (arg.StartsWith("--chunk=") && float.TryParse(arg["--chunk=".Length..], out float c)) _chunk = c;
        }
        DisplayServer.WindowSetVsyncMode(_vsync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        _enemies = Bootstrap.Services.Get<EnemySim>();
        _renderer = GetNode<SwarmRenderer>("../SwarmRenderer");
        _renderer.CastShadows = _shadows;
        _renderer.DisableVat = _noVat;
        _renderer.ChunkSize = _chunk;
        _renderer.DebugBoxMesh = _box;
        _type = _enemies.Types.TypeIdOf("enemy.skitter");
        CallDeferred(MethodName.Populate);
        Bootstrap.Services.Get<GameClock>().Register(this, EnemySim.TickOrder - 10);
    }

    public override void _ExitTree() => Bootstrap.Services.Get<GameClock>().Unregister(this);

    private void Populate()
    {
        for (int i = 0; i < Target; i++) _enemies.Spawn(_type, new Vector3(Rand(-90, 90), 0, Rand(-130, 50)));
    }

    public void SimTick(long tick, float dt)
    {
        for (int i = _enemies.Count - 1; i >= 0; i--)
        {
            int s = _enemies.ActiveSlot(i);
            if (_enemies.State[s] != EnemyState.AtGoal) continue;
            _enemies.Despawn(s, DespawnReason.Removed);
            _enemies.Spawn(_type, new Vector3(Rand(-90, 90), 0, Rand(-140, -80)));
        }
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_elapsed < WarmupSeconds) return;
        if (_reallocAtStart < 0)
        {
            _reallocAtStart = _renderer.Reallocations;
            _gc0Start = GC.CollectionCount(0); _gc1Start = GC.CollectionCount(1); _gc2Start = GC.CollectionCount(2);
        }
        _renderMax = Math.Max(_renderMax, _renderer.LastUpdateMs);
        var vp = GetViewport().GetViewportRid();
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp), cpuR = RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
        double proc = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
        _gpuSum += gpu; _gpuMax = Math.Max(_gpuMax, gpu); _cpuRenderSum += cpuR; _cpuRenderMax = Math.Max(_cpuRenderMax, cpuR);
        _processMax = Math.Max(_processMax, proc); _timedFrames++;
        _simMax = Math.Max(_simMax, _enemies.LastTickMs);
        if (_frames < _frameMs.Length) _frameMs[_frames] = delta * 1000.0;
        if (delta * 1000.0 > 20.0 && _spikes.Count < 12)
            _spikes.Add($"{_elapsed - WarmupSeconds:0.00}s:{delta * 1000.0:0}ms(realloc {_renderer.Reallocations - _reallocAtStart})");
        _frames++;
        _simSum += _enemies.LastTickMs;
        _renderSum += _renderer.LastUpdateMs;
        long draws = (long)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        _drawCallsSum += draws;
        _drawCallsMax = Math.Max(_drawCallsMax, draws);
        if (_elapsed < WarmupSeconds + Seconds) return;

        int n = Math.Min(_frames, _frameMs.Length);
        var sorted = _frameMs.Take(n).OrderBy(x => x).ToArray();
        double avgMs = sorted.Average();
        double p99 = sorted[(int)(n * 0.99)];
        double fps = 1000.0 / avgMs, low1 = 1000.0 / p99;
        var size = GetViewport().GetVisibleRect().Size;
        var renderSize = GetWindow().Size;
        bool optimized = typeof(EnemySim).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
            is not [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];
        bool pass = fps >= 60.0 && low1 >= 50.0;
        GD.Print($"BENCH swarm_render: enemies={_enemies.Count} vsync={(_vsync ? "on" : "off")} refresh={DisplayServer.ScreenGetRefreshRate():0}Hz shadows={(_shadows ? "on" : "off")} chunk={_chunk}m window={renderSize.X}x{renderSize.Y} canvas={size.X}x{size.Y} gpu={RenderingServer.GetVideoAdapterName()}");
        GD.Print($"BENCH   fps avg={fps:0.0} 1%low={low1:0.0} frame ms avg={avgMs:0.00} p99={p99:0.00} frames={n} -> {(pass ? "PASS" : "FAIL")} (avg >= 60, 1% low >= 50)");
        GD.Print($"BENCH   draw calls avg={_drawCallsSum / (double)n:0} max={_drawCallsMax} (all geometry incl. shadow passes); swarm chunks={_renderer.ActiveChunks}");
        GD.Print($"BENCH   swarm sim ms/tick avg={_simSum / n:0.000} render update ms/frame avg={_renderSum / n:0.000} build={(optimized ? "optimized" : "DEBUG")}");
        int over20 = sorted.Count(x => x > 20.0);
        GD.Print($"BENCH   frames > 20 ms: {over20} | bucket reallocations during measurement: {_renderer.Reallocations - _reallocAtStart}");
        GD.Print($"BENCH   first spikes: {string.Join(" ", _spikes)}");
        GD.Print($"BENCH   GPU render ms avg={_gpuSum / _timedFrames:0.00} max={_gpuMax:0.00} | CPU render ms avg={_cpuRenderSum / _timedFrames:0.00} max={_cpuRenderMax:0.00} | process ms max={_processMax:0.00}");
        GD.Print($"BENCH   GC gen0/1/2 during measurement: {GC.CollectionCount(0) - _gc0Start}/{GC.CollectionCount(1) - _gc1Start}/{GC.CollectionCount(2) - _gc2Start} | max render update {_renderMax:0.00} ms, max sim tick {_simMax:0.00} ms");
        GetTree().Quit(pass ? 0 : 1);
    }

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
}
