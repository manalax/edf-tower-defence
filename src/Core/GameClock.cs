namespace Bulwark.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics;

/// <summary>A system stepped once per fixed simulation tick.</summary>
public interface ISimTickable
{
    /// <param name="tick">The tick being simulated (first tick is 1).</param>
    /// <param name="dt">Fixed tick length in seconds.</param>
    void SimTick(long tick, float dt);
}

/// <summary>
/// Fixed-step simulation clock (ARCHITECTURE §3.1): accumulates variable frame time and runs
/// whole 30 Hz ticks, exposing <see cref="Alpha"/> for render interpolation between the
/// previous and current sim state. Pure C#; driven by <see cref="Bootstrap"/> from <c>_Process</c>.
/// </summary>
public sealed class GameClock
{
    public const int DefaultTickRate = 30;
    public const int DefaultMaxTicksPerFrame = 5;

    // Absorbs floating-point error so e.g. 60 frames of 1/60 s yield exactly 30 ticks.
    private const double Epsilon = 1e-9;

    private readonly List<Entry> _tickables = new();
    private Entry[] _snapshot = Array.Empty<Entry>();
    private double _accumulator;
    private float _timeScale = 1f;

    public GameClock(int tickRate = DefaultTickRate, int maxTicksPerFrame = DefaultMaxTicksPerFrame)
    {
        if (tickRate <= 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
        if (maxTicksPerFrame <= 0) throw new ArgumentOutOfRangeException(nameof(maxTicksPerFrame));
        TickRate = tickRate;
        TickDelta = 1.0 / tickRate;
        MaxTicksPerFrame = maxTicksPerFrame;
    }

    public int TickRate { get; }

    /// <summary>Fixed tick length in seconds.</summary>
    public double TickDelta { get; }

    /// <summary>Catch-up cap per frame; excess time is dropped to avoid a spiral of death.</summary>
    public int MaxTicksPerFrame { get; }

    /// <summary>Number of ticks simulated so far (0 before the first tick).</summary>
    public long Tick { get; private set; }

    /// <summary>Interpolation factor in [0, 1): how far real time is past the latest tick.</summary>
    public float Alpha => (float)(_accumulator / TickDelta);

    /// <summary>Total simulated time in seconds.</summary>
    public double SimTime => Tick * TickDelta;

    /// <summary>Real time discarded by the catch-up cap since construction (debug stat).</summary>
    public double DroppedTime { get; private set; }

    public bool Paused { get; set; }

    /// <summary>Wall-clock milliseconds spent running ticks during the last <see cref="Advance"/> (debug stat).</summary>
    public double LastAdvanceMs { get; private set; }

    /// <summary>Ticks run by the last <see cref="Advance"/>.</summary>
    public int LastAdvanceTicks { get; private set; }

    /// <summary>Debug time scale (1 = real time). Must be ≥ 0.</summary>
    public float TimeScale
    {
        get => _timeScale;
        set => _timeScale = value >= 0f ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Registers a system. Lower <paramref name="order"/> runs first; ties run in registration order.</summary>
    public void Register(ISimTickable tickable, int order = 0)
    {
        ArgumentNullException.ThrowIfNull(tickable);
        foreach (var e in _tickables)
            if (ReferenceEquals(e.Tickable, tickable))
                throw new InvalidOperationException("Tickable already registered.");

        int i = _tickables.Count;
        while (i > 0 && _tickables[i - 1].Order > order) i--;
        _tickables.Insert(i, new Entry(tickable, order));
        _snapshot = _tickables.ToArray();
    }

    public bool Unregister(ISimTickable tickable)
    {
        for (int i = 0; i < _tickables.Count; i++)
        {
            if (!ReferenceEquals(_tickables[i].Tickable, tickable)) continue;
            _tickables.RemoveAt(i);
            _snapshot = _tickables.ToArray();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Adds a frame's real time and runs all whole ticks that are due (at most <see cref="MaxTicksPerFrame"/>).
    /// </summary>
    /// <returns>The number of ticks run.</returns>
    public int Advance(double frameDelta)
    {
        if (frameDelta < 0 || double.IsNaN(frameDelta)) throw new ArgumentOutOfRangeException(nameof(frameDelta));
        if (Paused)
        {
            LastAdvanceMs = 0;
            LastAdvanceTicks = 0;
            return 0;
        }

        _accumulator += frameDelta * _timeScale;

        double cap = MaxTicksPerFrame * TickDelta;
        if (_accumulator > cap + Epsilon)
        {
            // Keep the fractional part so interpolation stays smooth after a hitch.
            double excess = Math.Floor((_accumulator - cap) / TickDelta + Epsilon) * TickDelta;
            DroppedTime += excess;
            _accumulator -= excess;
        }

        long start = Stopwatch.GetTimestamp();
        int steps = 0;
        float dt = (float)TickDelta;
        while (_accumulator + Epsilon >= TickDelta && steps < MaxTicksPerFrame)
        {
            _accumulator -= TickDelta;
            Tick++;
            steps++;
            var snapshot = _snapshot;
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i].Tickable.SimTick(Tick, dt);
        }

        if (_accumulator < 0) _accumulator = 0;
        if (_accumulator >= TickDelta) _accumulator = TickDelta - Epsilon; // only reachable via rounding
        LastAdvanceMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        LastAdvanceTicks = steps;
        return steps;
    }

    private readonly record struct Entry(ISimTickable Tickable, int Order);
}
