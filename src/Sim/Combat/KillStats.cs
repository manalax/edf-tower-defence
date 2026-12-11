namespace Bulwark.Sim.Combat;

using System.Collections.Generic;
using System.Diagnostics;
using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;

/// <summary>
/// Kill and hit bookkeeping (F2.5): total and per-owner kills from <see cref="EnemyKilled"/>, and the last time
/// each owner's projectile hit an enemy or corpse (HUD hit-confirm). Team points come in F3.2.
/// </summary>
public sealed class KillStats
{
    private readonly Dictionary<int, int> _kills = new();
    private readonly Dictionary<int, long> _lastHit = new();

    public KillStats(EventBus events)
    {
        events.Subscribe<EnemyKilled>(OnKilled);
        events.Subscribe<ProjectileImpact>(OnImpact);
    }

    public int Total { get; private set; }

    public long Hits { get; private set; }

    public int KillsBy(int owner) => _kills.TryGetValue(owner, out int n) ? n : 0;

    /// <summary>Milliseconds since <paramref name="owner"/> last hit an enemy or corpse (∞ if never).</summary>
    public double MsSinceLastHit(int owner) =>
        _lastHit.TryGetValue(owner, out long t) ? Stopwatch.GetElapsedTime(t).TotalMilliseconds : double.PositiveInfinity;

    public void Reset()
    {
        _kills.Clear();
        _lastHit.Clear();
        Total = 0;
        Hits = 0;
    }

    private void OnKilled(in EnemyKilled e)
    {
        Total++;
        _kills[e.KillerId] = KillsBy(e.KillerId) + 1;
    }

    private void OnImpact(in ProjectileImpact e)
    {
        if (e.Surface is not (ImpactSurface.Enemy or ImpactSurface.Corpse)) return;
        Hits++;
        _lastHit[e.OwnerId] = Stopwatch.GetTimestamp();
    }
}
