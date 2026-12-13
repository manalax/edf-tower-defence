namespace Bulwark.Tests.Bench;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Benchmark (F2.7 AC: 10,000 live enemy projectiles with sim ≤ 2 ms). On the greybox (flow solid grid with prop
/// tops), keeps 10,000 globs live: high arcs fired at random points 20–60 m away and low skims near the ground, so
/// terrain, props, mechs (4 invulnerable stand-ins), 2,000 walking enemies and 500 corpses are all tested.
/// Reports EnemyProjectiles ms/tick (median/p95/max), impacts/s and hits by surface. Exits 1 if the median > 2 ms.
///   godot --headless --path . res://tests/bench/enemy_projectiles.tscn [-- --target=N]
/// Use the optimized build (CLAUDE.md). Run windowed to also see the renderer upload cost.
/// </summary>
public partial class EnemyProjectileBench : Node, ISimTickable
{
    [Export] public int Target { get; set; } = 10_000;
    [Export] public float Seconds { get; set; } = 10f;

    private const int WarmupTicks = 90;
    private EnemyProjectiles _globs = null!;
    private EnemySim _enemies = null!;
    private CorpseSim _corpses = null!;
    private HeightField? _hf;
    private readonly Random _rng = new(11);
    private long _ticks;
    private double _elapsed;
    private readonly double[] _ms = new double[20_000];
    private int _n;
    private long _liveSum, _impacts0;
    private readonly long[] _bySurface = new long[5];

    private sealed class StandIn : IAggroTarget
    {
        public int TargetId { get; init; }
        public TargetKind Kind => TargetKind.Player;
        public Vector3 FeetPosition { get; init; }
        public Vector3 Velocity => Vector3.Zero;
        public float BodyRadius => 1.6f;
        public float BodyHeight => 4f;
        public bool IsAlive => true;
        public float KineticArmour => 400f;
        public float EnergyArmour => 300f;
        public CombatantKind CombatKind => CombatantKind.Player;
        public void ApplyDamage(in DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) { }
    }

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--target=") && int.TryParse(arg["--target=".Length..], out int t)) Target = t;
        _globs = Bootstrap.Services.Get<EnemyProjectiles>();
        _enemies = Bootstrap.Services.Get<EnemySim>();
        _corpses = Bootstrap.Services.Get<CorpseSim>();
        Bootstrap.Services.Get<EventBus>().Subscribe<EnemyProjectileImpact>(OnImpact);
        CallDeferred(MethodName.Populate);
        Bootstrap.Services.Get<GameClock>().Register(this, EnemyProjectiles.TickOrder - 5);
    }

    public override void _ExitTree() => Bootstrap.Services.Get<GameClock>().Unregister(this);

    private void OnImpact(in EnemyProjectileImpact e)
    {
        if (_ticks > WarmupTicks) _bySurface[(int)e.Surface]++;
    }

    private void Populate()
    {
        _hf = Bootstrap.Services.Get<SimWorld>().HeightField;
        var targets = Bootstrap.Services.Get<AggroTargets>();
        int id = 2000;
        foreach (var (x, z) in new[] { (-40f, -40f), (40f, -40f), (-40f, 40f), (40f, 40f) })
            targets.Add(new StandIn { TargetId = id++, FeetPosition = new Vector3(x, Ground(x, z), z) });
        byte skitter = _enemies.Types.TypeIdOf("enemy.skitter");
        for (int i = 0; i < 2000; i++) _enemies.Spawn(skitter, new Vector3(Rand(-120, 120), 0, Rand(-130, 60)));
        for (int i = 0; i < CorpseSim.MaxCorpses; i++) _corpses.Spawn(skitter, new Vector3(Rand(-80, 80), 0, Rand(-80, 80)), Vector3.Zero, 0f);
    }

    private float Ground(float x, float z) => _hf?.Sample(x, z) ?? 0f;

    public void SimTick(long tick, float dt)
    {
        _ticks++;
        // Top up to the target live count.
        int need = Target - _globs.Count;
        for (int i = 0; i < need; i++)
        {
            float x = Rand(-110, 110), z = Rand(-120, 80);
            bool low = _rng.NextDouble() < 0.25;
            var from = new Vector3(x, Ground(x, z) + (low ? 1f : Rand(2f, 30f)), z);
            float ang = Rand(0, MathF.Tau), dist = Rand(20, 60);
            float tx = x + MathF.Cos(ang) * dist, tz = z + MathF.Sin(ang) * dist;
            var to = new Vector3(tx, Ground(tx, tz) + 1f, tz);
            var v = low ? (to - from).Normalized() * 40f : Ballistics.SolveArc(from, to, 40f, 20f);
            _globs.Launch(new EnemyProjectileSpawn
            {
                Position = from, Velocity = v, Gravity = low ? 2f : 20f, Lifetime = 4f, Damage = 150f,
                DamageType = Bulwark.Mech.DamageType.Energy, Splash = 1.5f, Impulse = 2f,
            });
        }
    }

    public override void _Process(double delta)
    {
        if (_ticks <= WarmupTicks) return;
        if (_n == 0) _impacts0 = _globs.TotalImpacts;
        if (_n < _ms.Length && _globs.LastTickMs > 0)
        {
            _ms[_n] = _globs.LastTickMs;
            _liveSum += _globs.Count;
            _n++;
        }
        _elapsed += delta;
        if (_elapsed < Seconds || _n == 0) return;
        var s = _ms.Take(_n).OrderBy(x => x).ToArray();
        double med = s[_n / 2], p95 = s[(int)(_n * 0.95)], max = s[_n - 1];
        bool optimized = typeof(EnemyProjectiles).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
            is not [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];
        bool pass = med <= 2.0;
        double secs = _elapsed;
        GD.Print($"BENCH enemy_projectiles: live avg={_liveSum / (double)_n:0} target={Target} dropped={_globs.Dropped} enemies={_enemies.Count} corpses={_corpses.Count}");
        GD.Print($"BENCH   sim ms/tick median={med:0.000} p95={p95:0.000} max={max:0.000} (budget 2 ms) -> {(pass ? "PASS" : "FAIL")}");
        GD.Print($"BENCH   impacts/s={(_globs.TotalImpacts - _impacts0) / secs:0} terrain={_bySurface[0]} static={_bySurface[1]} mech={_bySurface[2]} corpse={_bySurface[3]} enemy={_bySurface[4]}");
        GD.Print($"BENCH   enemy sim ms/tick={_enemies.LastTickMs:0.000} corpse ms={_corpses.LastTickMs:0.000} build={(optimized ? "optimized" : "DEBUG")}");
        GetTree().Quit(pass ? 0 : 1);
    }

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
}
