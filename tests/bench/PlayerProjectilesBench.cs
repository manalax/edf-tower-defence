namespace Bulwark.Tests.Bench;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Benchmark (F1.5): keeps N player projectiles live over the greybox map (default 2,000, about 4× a
/// realistic 4-player peak), re-spawning as rounds hit (~3 k impacts/s), and reports sim ms per tick and
/// renderer ms per frame. Exits 1 if the median sim tick exceeds 2 ms.
/// Measure an optimized build: the editor's Debug build has the JIT optimizer off (~1.5–2× slower):
///   dotnet build Bulwark.sln -p:Optimize=true --no-incremental
///   godot --headless --path . res://tests/bench/player_projectiles.tscn [-- --target=4000] [--terrain-only] [--isolated]
///   dotnet build Bulwark.sln --no-incremental   (back to the normal Debug build)
/// </summary>
public partial class PlayerProjectilesBench : Node, ISimTickable
{
    [Export] public int Target { get; set; } = 2000;
    [Export] public float Seconds { get; set; } = 10f;
    [Export] public double BudgetMs { get; set; } = 2.0;

    /// <summary>Profiling switch: drop the static-prop raycaster to isolate heightfield cost.</summary>
    [Export] public bool TerrainOnly { get; set; }

    private const int WarmupTicks = 30;

    private PlayerProjectiles _projectiles = null!;
    private SimWorld _world = null!;
    private ProjectileRenderer _renderer = null!;
    private readonly Random _rng = new(1234);
    private double _elapsed;
    private long _ticks;
    private double _simSum, _simMax, _renderSum, _renderMax;
    private long _frames;
    private long _impactsAtStart;
    private readonly double[] _simSamples = new double[20_000];
    private int _simSampleCount;

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        _projectiles = Bootstrap.Services.Get<PlayerProjectiles>();
        _world = Bootstrap.Services.Get<SimWorld>();
        _renderer = GetNode<ProjectileRenderer>("../ProjectileRenderer");
        if (TerrainOnly || OS.GetCmdlineUserArgs().Contains("--terrain-only")) CallDeferred(MethodName.DropStatics);
        if (OS.GetCmdlineUserArgs().Contains("--isolated")) CallDeferred(MethodName.IsolatedProbe);
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--target=") && int.TryParse(arg["--target=".Length..], out int t)) Target = t;
        Bootstrap.Services.Get<GameClock>().Register(this, ProjectileSystem.TickOrder - 10); // top up before the system runs
    }

    public override void _ExitTree() => Bootstrap.Services.Get<GameClock>().Unregister(this);

    public void SimTick(long tick, float dt)
    {
        var pool = _projectiles.Pool;
        var hf = _world.HeightField;
        while (pool.Count < Target && hf is not null)
        {
            float x = Rand(-140, 140), z = Rand(-140, 140);
            var pos = new Vector3(x, hf.Sample(x, z) + Rand(10, 60), z);
            float yaw = Rand(0, MathF.Tau), pitch = Rand(-0.6f, 0.05f), speed = Rand(150, 400);
            var dir = new Vector3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));
            pool.Spawn(new ProjectileSpawn { Position = pos, Velocity = dir * speed, Lifetime = 3f, Damage = 1f });
        }
        if (++_ticks == WarmupTicks) _impactsAtStart = _projectiles.System.TotalImpacts;
    }

    public override void _Process(double delta)
    {
        if (_ticks <= WarmupTicks) return;
        double sim = _projectiles.System.LastTickMs;
        _simSum += sim;
        _simMax = Math.Max(_simMax, sim);
        if (_simSampleCount < _simSamples.Length) _simSamples[_simSampleCount++] = sim;
        _renderSum += _renderer.LastUpdateMs;
        _renderMax = Math.Max(_renderMax, _renderer.LastUpdateMs);
        _frames++;
        _elapsed += delta;
        if (_elapsed < Seconds) return;

        double simAvg = _simSum / _frames, renderAvg = _renderSum / _frames;
        Array.Sort(_simSamples, 0, _simSampleCount);
        double median = _simSamples[_simSampleCount / 2], p95 = _simSamples[(int)(_simSampleCount * 0.95)];
        long impacts = _projectiles.System.TotalImpacts - _impactsAtStart;
        GD.Print($"BENCH player_projectiles: live={_projectiles.Pool.Count} frames={_frames} fps={_frames / _elapsed:0}");
        GD.Print($"BENCH   sim ms/tick avg={simAvg:0.000} median={median:0.000} p95={p95:0.000} max={_simMax:0.000} (budget {BudgetMs} ms, judged on median)");
        GD.Print($"BENCH   build: {(IsOptimized() ? "optimized" : "DEBUG (JIT optimizer off; numbers ~2x high)")}");
        GD.Print($"BENCH   render ms/frame avg={renderAvg:0.000} max={_renderMax:0.000}");
        GD.Print($"BENCH   impacts={impacts} ({impacts / _elapsed:0}/s) dropped={_projectiles.Pool.Dropped}");
        if (_world.Statics is PhysicsStaticRaycaster r)
            GD.Print($"BENCH   static boxes={r.BoxCount} segment tests={r.Tests} physics rays={r.PhysicsRays} ({100.0 * r.PhysicsRays / Math.Max(1, r.Tests):0.0}%)");
        GetTree().Quit(median <= BudgetMs ? 0 : 1);
    }

    private static bool IsOptimized() =>
        typeof(ProjectileSystem).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false) is not
            [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];

    /// <summary>Same workload on a private pool, stepped back-to-back outside the game loop (diagnostic).</summary>
    private void IsolatedProbe()
    {
        var world = new SimWorld();
        world.SetMap(_world.HeightField, null);
        var pool = new ProjectilePool(4096);
        var sys = new ProjectileSystem(pool, world, null);
        double total = 0;
        int n = 0;
        for (int tick = 0; tick < 400; tick++)
        {
            while (pool.Count < Target)
            {
                float x = Rand(-140, 140), z = Rand(-140, 140);
                var pos = new Vector3(x, world.HeightField!.Sample(x, z) + Rand(10, 60), z);
                float yaw = Rand(0, MathF.Tau), pitch = Rand(-0.6f, 0.05f), speed = Rand(150, 400);
                var dir = new Vector3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));
                pool.Spawn(new ProjectileSpawn { Position = pos, Velocity = dir * speed, Lifetime = 3f, Damage = 1f });
            }
            sys.Step(1f / 30f);
            if (tick >= 100) { total += sys.LastTickMs; n++; }
        }
        GD.Print($"BENCH   isolated loop (same process, terrain only): {total / n:0.000} ms/tick");
    }

    private void DropStatics() => _world.SetMap(_world.HeightField, null);

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
}
