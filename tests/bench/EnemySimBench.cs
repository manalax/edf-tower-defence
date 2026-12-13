namespace Bulwark.Tests.Bench;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Benchmark (F2.1 AC): N Skitters (default 2,000) walking over the greybox to the FOB; arrivals are
/// despawned and respawned at a random map edge so everyone keeps moving (and spawn/despawn is exercised).
/// Reports EnemySim ms per tick (median/p95/max, in the game loop), the hash-rebuild share and the
/// placeholder renderer's ms per frame. Exits 1 if the median sim tick exceeds 3 ms.
/// Measure an optimized build (see CLAUDE.md):
///   godot --headless --path . res://tests/bench/enemy_sim.tscn [-- --target=4000]
/// </summary>
public partial class EnemySimBench : Node, ISimTickable
{
    [Export] public int Target { get; set; } = 2000;
    [Export] public float Seconds { get; set; } = 10f;
    [Export] public double BudgetMs { get; set; } = 3.0;

    private const int WarmupTicks = 30;
    private EnemySim _enemies = null!;
    private SwarmRenderer _renderer = null!;
    private byte _type;
    private readonly Random _rng = new(99);
    private long _ticks;
    private double _elapsed;
    private readonly double[] _sim = new double[20_000];
    private readonly double[] _hash = new double[20_000];
    private int _n;
    private double _renderSum, _renderMax;
    private long _frames, _respawned;
    private long _checksSum;
    private bool _aggro;
    private long _decisionsSum, _engagedSum, _attackingSum;

    /// <summary>Invulnerable stand-in mech for --aggro (F2.6): enemies engage and bite it, it never dies.</summary>
    private sealed class StandIn : Bulwark.Sim.Combat.IAggroTarget
    {
        public int TargetId { get; init; }
        public Bulwark.Sim.Combat.TargetKind Kind => Bulwark.Sim.Combat.TargetKind.Player;
        public Vector3 FeetPosition { get; init; }
        public Vector3 Velocity => Vector3.Zero;
        public float BodyRadius => 1.6f;
        public float BodyHeight => 4f;
        public bool IsAlive => true;
        public float KineticArmour => 400f;
        public float EnergyArmour => 300f;
        public Bulwark.Sim.Combat.CombatantKind CombatKind => Bulwark.Sim.Combat.CombatantKind.Player;
        public void ApplyDamage(in Bulwark.Sim.Combat.DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId) { }
    }

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        bool separation = true;
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--target=") && int.TryParse(arg["--target=".Length..], out int t)) Target = t;
            if (arg == "--no-separation") separation = false;
            if (arg == "--aggro") _aggro = true;
        }
        _enemies = Bootstrap.Services.Get<EnemySim>();
        _enemies.SeparationEnabled = separation;
        if (_aggro)
        {
            // A 4×4 grid of stand-in mechs 70 m apart over the play area: most of the swarm is within aggro range.
            var aggroTargets = Bootstrap.Services.Get<Bulwark.Sim.Combat.AggroTargets>();
            var hf = Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().HeightField;
            int id = 1000;
            for (int gx = 0; gx < 4; gx++)
                for (int gz = 0; gz < 4; gz++)
                {
                    float x = -105 + gx * 70, z = -125 + gz * 60;
                    aggroTargets.Add(new StandIn { TargetId = id++, FeetPosition = new Vector3(x, hf?.Sample(x, z) ?? 0f, z) });
                }
        }
        _renderer = GetNode<SwarmRenderer>("../EnemyRenderer");
        _type = _enemies.Types.TypeIdOf("enemy.skitter");
        CallDeferred(MethodName.Populate);
        Bootstrap.Services.Get<GameClock>().Register(this, EnemySim.TickOrder - 10);
    }

    public override void _ExitTree() => Bootstrap.Services.Get<GameClock>().Unregister(this);

    private void Populate()
    {
        for (int i = 0; i < Target; i++) _enemies.Spawn(_type, new Vector3(Rand(-140, 140), 0, Rand(-140, 60)));
    }

    private Vector3 EdgePoint()
    {
        float u = Rand(-140, 140);
        return (_rng.Next(3)) switch
        {
            0 => new Vector3(u, 0, -140),
            1 => new Vector3(-140, 0, Rand(-140, 40)),
            _ => new Vector3(140, 0, Rand(-140, 40)),
        };
    }

    /// <summary>Recycle arrivals before the sim steps.</summary>
    public void SimTick(long tick, float dt)
    {
        for (int i = _enemies.Count - 1; i >= 0; i--)
        {
            int s = _enemies.ActiveSlot(i);
            if (_enemies.State[s] != EnemyState.AtGoal) continue;
            _enemies.Despawn(s, DespawnReason.Removed);
            _enemies.Spawn(_type, EdgePoint());
            _respawned++;
        }
        _ticks++;
    }

    public override void _Process(double delta)
    {
        if (_ticks <= WarmupTicks) return;
        if (_n < _sim.Length && _enemies.LastTickMs > 0)
        {
            _sim[_n] = _enemies.LastTickMs;
            _hash[_n] = _enemies.LastHashMs;
            _checksSum += _enemies.LastNeighbourChecks;
            _decisionsSum += _enemies.LastDecisions;
            _engagedSum += _enemies.EngagedCount;
            _attackingSum += _enemies.AttackingCount;
            _n++;
        }
        _renderSum += _renderer.LastUpdateMs;
        _renderMax = Math.Max(_renderMax, _renderer.LastUpdateMs);
        _frames++;
        _elapsed += delta;
        if (_elapsed < Seconds) return;

        var sim = _sim.Take(_n).OrderBy(x => x).ToArray();
        var hash = _hash.Take(_n).OrderBy(x => x).ToArray();
        double median = sim[_n / 2], p95 = sim[(int)(_n * 0.95)], max = sim[^1];
        bool optimized = typeof(EnemySim).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
            is not [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];
        GD.Print($"BENCH enemy_sim: alive={_enemies.Count} frames={_frames} fps={_frames / _elapsed:0} respawned={_respawned}");
        GD.Print($"BENCH   sim ms/tick median={median:0.000} p95={p95:0.000} max={max:0.000} (budget {BudgetMs} ms, judged on median)");
        GD.Print($"BENCH   hash rebuild ms median={hash[_n / 2]:0.000}");
        GD.Print($"BENCH   aggro={(_aggro ? "on" : "off")} decisions/tick avg={_decisionsSum / (double)Math.Max(1, _n):0} engaged avg={_engagedSum / (double)Math.Max(1, _n):0} attacking avg={_attackingSum / (double)Math.Max(1, _n):0}");
        GD.Print($"BENCH   separation={(_enemies.SeparationEnabled ? "on" : "off")} neighbour checks/tick avg={_checksSum / Math.Max(1, _n):0} | deep overlap now={_enemies.OverlapFraction() * 100f:0.0}%");
        GD.Print($"BENCH   swarm render ms/frame avg={_renderSum / _frames:0.000} max={_renderMax:0.000}");
        GD.Print($"BENCH   build: {(optimized ? "optimized" : "DEBUG (JIT optimizer off; numbers ~2x high)")}");
        GetTree().Quit(median <= BudgetMs ? 0 : 1);
    }

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
}
