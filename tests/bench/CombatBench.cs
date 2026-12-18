namespace Bulwark.Tests.Bench;

using System;
using System.Linq;
using Bulwark.Core;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Benchmark (F2.5 AC): 2,000 Skitters walking the greybox, a 500-corpse pile field, and a heavy player fire
/// stream (900 machine-gun rounds/s, half aimed high so ~450+ are live, plus a 4-missile splash salvo every
/// second) into the swarm. Killed
/// enemies are replaced at a map edge so the population stays at N. Reports EnemySim, CorpseSim and
/// ProjectileSystem ms per tick (median/p95/max, in the game loop). Exits 1 if a median is over budget
/// (swarm 3 ms, projectiles 2 ms, corpses 1 ms).
///   godot --headless --path . res://tests/bench/combat.tscn [-- --target=N]
/// Use the optimized build (CLAUDE.md).
/// </summary>
public partial class CombatBench : Node, ISimTickable
{
    [Export] public int Target { get; set; } = 2000;
    [Export] public float Seconds { get; set; } = 10f;

    private const int WarmupTicks = 60;
    private const int RoundsPerTick = 30; // half aimed high (full ~1 s flight): ≈ 450+ live rounds
    private EnemySim _enemies = null!;
    private CorpseSim _corpses = null!;
    private PlayerProjectiles _projectiles = null!;
    private byte _type;
    private readonly Random _rng = new(5);
    private long _ticks;
    private double _elapsed;
    private readonly double[] _enemyMs = new double[20_000], _corpseMs = new double[20_000], _projMs = new double[20_000];
    private int _n;
    private long _killsAtStart, _gibsAtStart, _liveSum;

    public override void _Ready()
    {
        Bootstrap.FreezeOnFail = false; // benches are not missions: a fallen FOB / downed stand-in must not pause the tree
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--target=") && int.TryParse(arg["--target=".Length..], out int t)) Target = t;
            if (arg == "--squads") _withSquads = true;
            if (arg == "--wave") _withWave = true;
            if (arg == "--radar") _withRadar = true;
        }
        _enemies = Bootstrap.Services.Get<EnemySim>();
        _corpses = Bootstrap.Services.Get<CorpseSim>();
        _projectiles = Bootstrap.Services.Get<PlayerProjectiles>();
        _type = _enemies.Types.TypeIdOf("enemy.skitter");
        CallDeferred(MethodName.Populate);
        // Before the projectile system (+100), after weapons (+50): spawn this tick's fire.
        Bootstrap.Services.Get<GameClock>().Register(this, 60);
    }

    public override void _ExitTree() => Bootstrap.Services.Get<GameClock>().Unregister(this);

    private bool _withSquads;
    private bool _withWave;
    private bool _withRadar;
    private double _radarMsSum, _radarMsMax;
    private int _radarInRange, _radarSlow;
    private bool _waveBegun;
    private double _spawnerMsSum;
    private int _squadsBought;
    private double _squadMsSum;

    private void Populate()
    {

        for (int i = 0; i < Target; i++) _enemies.Spawn(_type, new Vector3(Rand(-140, 140), 0, Rand(-140, 40)));
        for (int i = 0; i < CorpseSim.MaxCorpses; i++)
            _corpses.Spawn(_type, new Vector3(Rand(-60, 60), 0, Rand(-20, 60)), Vector3.Zero, Rand(0, 6.28f));
    }

    public void SimTick(long tick, float dt)
    {
        if (_withSquads && _squadsBought < 6 && Bootstrap.Services.TryGet(out Bulwark.Sim.Squads.SquadSim? squads))
        {
            // F4.5: a full roster of Rifle Teams holding spread points across the field (once the FOB is up).
            Bootstrap.Services.Get<Bulwark.Sim.Td.TeamPoints>().Award(1000, Bulwark.Sim.Td.PointsReason.Debug, 1);
            var sq = squads.Buy(0, 1);
            if (sq is not null)
            {
                squads.Order(sq.Id, Bulwark.Sim.Squads.SquadOrderKind.HoldArea, new Vector3(-60 + 24 * _squadsBought, 0, 20), 15f, 0);
                _squadsBought++;
            }
        }
        if (_withWave && !_waveBegun)
        {
            // F5.2: a 600-Skitter wave from every spawn point over 10 s, on top of the kept population.
            _waveBegun = true;
            Bootstrap.Services.Get<Bulwark.Sim.Mission.WaveSpawner>().Begin(new Bulwark.Sim.Mission.WaveStats
            {
                Groups = new[] { new Bulwark.Sim.Mission.SpawnGroupStats { EnemyId = "enemy.skitter", Count = 600, SpawnPoint = "*", Duration = 10f } },
            });
        }
        _ticks++;
        // Keep the population: replace kills and arrivals at a map edge.
        for (int i = _enemies.Count - 1; i >= 0; i--)
        {
            int s = _enemies.ActiveSlot(i);
            if (_enemies.State[s] == EnemyState.AtGoal) _enemies.Despawn(s, DespawnReason.Removed);
        }
        while (_enemies.Count < Target && _enemies.Spawn(_type, new Vector3(Rand(-140, 140), 0, -140)) != 0) { }
        if (_enemies.Count == 0) return;

        // Fire: MG rounds from four gun positions at random live enemies; a missile salvo every second.
        var pool = _projectiles.Pool;
        for (int k = 0; k < RoundsPerTick; k++)
        {
            var gun = new Vector3(-30 + 20 * (k % 4), 0, 90);
            gun.Y = 3f + (Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().HeightField?.Sample(gun.X, gun.Z) ?? 0f);
            int s = _enemies.ActiveSlot(_rng.Next(_enemies.Count));
            var aim = _enemies.Position[s] + (k % 2 == 0 ? Vector3.Zero : new Vector3(0, 6f, 0)); // odd rounds miss high
            var dir = (aim - gun).Normalized();
            pool.Spawn(new ProjectileSpawn { Position = gun, Velocity = dir * 380f, Lifetime = 1.05f, Damage = 45f, Impulse = 1.5f, OwnerId = 1 });
        }
        if (_ticks % 30 == 0)
        {
            for (int k = 0; k < 4; k++)
            {
                int s = _enemies.ActiveSlot(_rng.Next(_enemies.Count));
                var from = _enemies.Position[s] + new Vector3(0, 12, 12);
                pool.Spawn(new ProjectileSpawn
                {
                    Position = from, Velocity = (_enemies.Position[s] - from).Normalized() * 120f, Lifetime = 2f, Damage = 300f,
                    Impulse = 8f, SplashRadius = 4f, OwnerId = 1, VisualId = 1,
                });
            }
        }
    }

    public override void _Process(double delta)
    {
        if (_ticks <= WarmupTicks) return;
        if (_n == 0)
        {
            _killsAtStart = _enemies.TotalKilled;
            _gibsAtStart = _corpses.TotalGibbed;
        }
        if (_n < _enemyMs.Length)
        {
            _enemyMs[_n] = _enemies.LastTickMs;
            _corpseMs[_n] = _corpses.LastTickMs;
            _projMs[_n] = _projectiles.System.LastTickMs;
            if (_withSquads && Bootstrap.Services.TryGet(out Bulwark.Sim.Squads.SquadSim? sqs)) _squadMsSum += sqs.LastTickMs;
            if (_withWave) _spawnerMsSum += Bootstrap.Services.Get<Bulwark.Sim.Mission.WaveSpawner>().LastTickMs;
            if (_withRadar)
            {
                // F5.5: the HUD radar's per-frame C# work (binning + route arrows + marshalling) around the field centre.
                var b = GetNode<Bootstrap>("/root/Bootstrap");
                var r = b.GetRadar(new Vector3(0, 0, -20), 0.3f, 150f);
                _radarMsSum += b.LastRadarMs;
                _radarMsMax = Math.Max(_radarMsMax, b.LastRadarMs);
                if (b.LastRadarMs > 1.0) _radarSlow++;
                _radarInRange = r["in_range"].AsInt32();
            }
            _liveSum += _projectiles.Pool.Count;
            _n++;
        }
        _elapsed += delta;
        if (_elapsed < Seconds) return;

        static (double Med, double P95, double Max) Stats(double[] a, int n)
        {
            var s = a.Take(n).OrderBy(x => x).ToArray();
            return (s[n / 2], s[(int)(n * 0.95)], s[n - 1]);
        }
        var e = Stats(_enemyMs, _n);
        var c = Stats(_corpseMs, _n);
        var p = Stats(_projMs, _n);
        bool optimized = typeof(EnemySim).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
            is not [System.Diagnostics.DebuggableAttribute { IsJITOptimizerDisabled: true }];
        bool pass = e.Med <= 3.0 && p.Med <= 2.0 && c.Med <= 1.0;
        GD.Print($"BENCH combat: enemies={_enemies.Count} corpses={_corpses.Count} live rounds avg={_liveSum / (double)_n:0} kills={_enemies.TotalKilled - _killsAtStart} gibs={_corpses.TotalGibbed - _gibsAtStart} in {_elapsed:0.0}s");
        GD.Print($"BENCH   enemy sim ms/tick median={e.Med:0.000} p95={e.P95:0.000} max={e.Max:0.000} (budget 3)");
        GD.Print($"BENCH   projectile ms/tick median={p.Med:0.000} p95={p.P95:0.000} max={p.Max:0.000} (budget 2)");
        GD.Print($"BENCH   corpse ms/tick median={c.Med:0.000} p95={c.P95:0.000} max={c.Max:0.000} (budget 1)");
        if (_withSquads && Bootstrap.Services.TryGet(out Bulwark.Sim.Squads.SquadSim? sq2))
            GD.Print($"BENCH   squads: bought={_squadsBought} left={sq2.Squads.Count} alive members={sq2.MembersAlive} squad sim ms/tick avg={_squadMsSum / _n:0.000}");
        if (_withRadar)
            GD.Print($"BENCH   radar: in range={_radarInRange} ms/frame avg={_radarMsSum / _n:0.000} max={_radarMsMax:0.000} frames>1ms={_radarSlow}/{_n} (budget 0.5)");
        if (_withWave)
        {
            var ws = Bootstrap.Services.Get<Bulwark.Sim.Mission.WaveSpawner>();
            GD.Print($"BENCH   wave: spawned={ws.GroupCount switch { 0 => 0, _ => ws.GroupSpawned(0) }}/600 remaining={ws.Remaining} spawner ms/tick avg={_spawnerMsSum / _n:0.0000}");
        }
        GD.Print($"BENCH   -> {(pass ? "PASS" : "FAIL")} build={(optimized ? "optimized" : "DEBUG")}");
        GetTree().Quit(pass ? 0 : 1);
    }

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
}
