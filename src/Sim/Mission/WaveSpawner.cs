namespace Bulwark.Sim.Mission;

using System;
using Bulwark.Core;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Spawns a mission wave's groups on their timeline (F5.2, GDD §9.3). Host-side, ticks just before
/// <see cref="MissionSim"/>. Each group's enemies are spread evenly from its start time over its duration and placed
/// at random within the spawn point's scatter radius. At the enemy cap spawns wait (they are owed, not lost) and resume
/// as slots free. <see cref="CountMultiplier"/> is the player-count scaling hook (1 until M6).
/// </summary>
public sealed class WaveSpawner : ISimTickable
{
    public const int TickOrder = 870;

    /// <summary>At most this many spawns per tick (catching up after the cap, or a Duration-0 group), to avoid hitches.</summary>
    public const int MaxSpawnsPerTick = 64;

    public const int MaxGroups = 32;

    private readonly EnemySim _enemies;
    private readonly SimWorld _world;
    private readonly EnemyTypeTable _types;

    // Per-group runtime state (preallocated; no per-tick allocation).
    private readonly byte[] _type = new byte[MaxGroups];
    private readonly int[] _point = new int[MaxGroups]; // −1 = round-robin
    private readonly int[] _total = new int[MaxGroups];
    private readonly int[] _spawned = new int[MaxGroups];
    private readonly float[] _start = new float[MaxGroups];
    private readonly float[] _duration = new float[MaxGroups];
    private int _groupCount;
    private int _roundRobin;
    private uint _rng = 0x9E3779B9u;

    public WaveSpawner(EnemySim enemies, SimWorld world, EnemyTypeTable types)
    {
        _enemies = enemies;
        _world = world;
        _types = types;
    }

    /// <summary>Player-count scaling hook: every group's count is multiplied by this (rounded, ≥ 1).</summary>
    public float CountMultiplier { get; set; } = 1f;

    /// <summary>A wave is being spawned (Begin called, not stopped).</summary>
    public bool Running { get; private set; }

    /// <summary>Seconds since <see cref="Begin"/>.</summary>
    public float Elapsed { get; private set; }

    /// <summary>Enemies of the current wave still to spawn (including any waiting on the cap).</summary>
    public int Remaining { get; private set; }

    /// <summary>Nothing left to spawn (or no wave).</summary>
    public bool Done => !Running || Remaining == 0;

    /// <summary>Bit i set = spawn point i has a group spawning from it right now (Command View pulse).</summary>
    public ulong ActivePoints { get; private set; }

    /// <summary>Wall time of the last tick, ms (benchmarks).</summary>
    public double LastTickMs { get; private set; }

    public int GroupCount => _groupCount;
    public int GroupTotal(int g) => _total[g];
    public int GroupSpawned(int g) => _spawned[g];

    /// <summary>Starts spawning <paramref name="wave"/>. Unknown enemy ids or spawn points throw (validated at load).</summary>
    public void Begin(WaveStats wave)
    {
        Stop();
        if (wave.Groups.Length > MaxGroups) throw new ArgumentException($"A wave has at most {MaxGroups} groups.");
        int remaining = 0;
        for (int g = 0; g < wave.Groups.Length; g++)
        {
            var s = wave.Groups[g];
            if (!_types.TryGetTypeId(s.EnemyId, out _type[g])) throw new ArgumentException($"Unknown enemy '{s.EnemyId}'.");
            int point = s.SpawnPoint switch
            {
                "" => 0,
                SpawnGroupStats.AnyPoint => -1,
                _ => _world.SpawnPointIndex(s.SpawnPoint) is var i && i >= 0 ? i : -2,
            };
            if (point == -2 || _world.SpawnPoints.Length == 0) throw new ArgumentException($"Unknown spawn point '{s.SpawnPoint}'.");
            _point[g] = point;
            _total[g] = Math.Max(1, (int)MathF.Round(s.Count * CountMultiplier));
            _spawned[g] = 0;
            _start[g] = Math.Max(0f, s.StartTime);
            _duration[g] = Math.Max(0f, s.Duration);
            remaining += _total[g];
        }
        _groupCount = wave.Groups.Length;
        Remaining = remaining;
        Elapsed = 0f;
        Running = true;
    }

    /// <summary>Drops everything still to spawn (wave ended, mission reset).</summary>
    public void Stop()
    {
        Running = false;
        _groupCount = 0;
        Remaining = 0;
        ActivePoints = 0;
    }

    public void SimTick(long tick, float dt)
    {
        if (!Running)
        {
            LastTickMs = 0;
            return;
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Step(dt);
        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    private void Step(float dt)
    {
        Elapsed += dt;
        ActivePoints = 0;
        int budget = MaxSpawnsPerTick;
        for (int g = 0; g < _groupCount; g++)
        {
            if (_spawned[g] >= _total[g] || Elapsed < _start[g]) continue;
            float f = _duration[g] <= 0f ? 1f : Math.Clamp((Elapsed - _start[g]) / _duration[g], 0f, 1f);
            int due = Math.Min(_total[g], (int)MathF.Ceiling(_total[g] * f - 1e-4f));
            int own = _point[g];
            if (own is >= 0 and < 64 && (own >= _world.SpawnPointEnabled.Length || _world.SpawnPointEnabled[own])) ActivePoints |= 1UL << own;
            while (_spawned[g] < due && budget > 0)
            {
                if (_enemies.Count >= _enemies.Capacity) return; // at the cap: owed, retried next tick
                int point = PointFor(g);
                if (point < 0) return; // every spawn point removed: owed until the mission resets
                if (point < 64) ActivePoints |= 1UL << point;
                if (_enemies.Spawn(_type[g], Scatter(point)) == 0) return;
                _spawned[g]++;
                Remaining--;
                budget--;
            }
        }
    }

    /// <summary>The group's spawn point, or round-robin over the enabled ones (also when its own point was removed
    /// by a destroyed Forward Hive, F5.3). −1 when no point is enabled.</summary>
    private int PointFor(int g)
    {
        var enabled = _world.SpawnPointEnabled;
        int own = _point[g];
        if (own >= 0 && (own >= enabled.Length || enabled[own])) return own;
        int n = _world.SpawnPoints.Length;
        for (int k = 0; k < n; k++)
        {
            int p = _roundRobin++ % n;
            if (p >= enabled.Length || enabled[p]) return p;
        }
        return -1;
    }

    private Vector3 Scatter(int point)
    {
        var c = _world.SpawnPoints[point];
        float radius = point < _world.SpawnRadii.Length ? _world.SpawnRadii[point] : SimWorld.DefaultSpawnRadius;
        float a = NextFloat() * MathF.Tau, r = MathF.Sqrt(NextFloat()) * radius;
        return c + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
    }

    private float NextFloat()
    {
        uint x = _rng;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rng = x;
        return (x >> 8) * (1f / 16777216f);
    }
}
