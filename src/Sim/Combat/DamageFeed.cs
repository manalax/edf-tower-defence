namespace Bulwark.Sim.Combat;

using System;
using System.Diagnostics;
using Bulwark.Core;
using Godot;

/// <summary>
/// Recent damage taken per mech (F2.6), for the HUD's direction arcs and vignette: a small ring buffer of
/// {from-direction, amount, time} filled from <see cref="MechDamaged"/>. Presentation-facing; no game logic.
/// </summary>
public sealed class DamageFeed
{
    public const int Capacity = 32;

    private readonly int[] _peer = new int[Capacity];
    private readonly Vector3[] _from = new Vector3[Capacity];
    private readonly float[] _amount = new float[Capacity];
    private readonly long[] _time = new long[Capacity];
    private int _next;

    public DamageFeed(EventBus events) => events.Subscribe<MechDamaged>(OnDamaged);

    public long Total { get; private set; }

    private void OnDamaged(in MechDamaged e)
    {
        _peer[_next] = e.PeerId;
        _from[_next] = e.FromDirection;
        _amount[_next] = e.Amount;
        _time[_next] = Stopwatch.GetTimestamp();
        _next = (_next + 1) % Capacity;
        Total++;
    }

    /// <summary>Hits on <paramref name="peer"/> younger than <paramref name="maxAgeMs"/>: (from-direction, amount, age ms).</summary>
    public int Recent(int peer, double maxAgeMs, Span<(Vector3 From, float Amount, double AgeMs)> results)
    {
        int n = 0;
        for (int k = 0; k < Capacity && n < results.Length; k++)
        {
            int i = (_next - 1 - k + Capacity) % Capacity;
            if (_time[i] == 0 || _peer[i] != peer) continue;
            double age = Stopwatch.GetElapsedTime(_time[i]).TotalMilliseconds;
            if (age > maxAgeMs) break; // newest first: everything after is older
            results[n++] = (_from[i], _amount[i], age);
        }
        return n;
    }
}
