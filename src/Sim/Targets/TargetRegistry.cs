namespace Bulwark.Sim.Targets;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>Something the FCS can lock onto, as seen this tick.</summary>
public struct LockCandidate
{
    /// <summary>Stable, globally unique target ID (each source owns an ID range).</summary>
    public int Id;

    public Vector3 Position;

    /// <summary>World velocity, m/s (for lead prediction).</summary>
    public Vector3 Velocity;

    /// <summary>Rough body radius, m.</summary>
    public float Radius;
}

/// <summary>
/// A set of lockable targets (training dummies now; the enemy swarm in F2). Implementations expose
/// their current state by index without allocating.
/// </summary>
public interface ILockTargetSource
{
    int Count { get; }

    void Get(int index, out LockCandidate candidate);

    bool TryGetById(int id, out LockCandidate candidate);
}

/// <summary>
/// All lockable target sources (service). ID ranges: dummies 1,000,000+; enemies (F2) 1..65535.
/// Iterating is allocation-free; registering/unregistering is setup-time only.
/// </summary>
public sealed class TargetRegistry
{
    private ILockTargetSource[] _sources = Array.Empty<ILockTargetSource>();

    public int SourceCount => _sources.Length;

    public ILockTargetSource Source(int index) => _sources[index];

    public void Add(ILockTargetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Array.IndexOf(_sources, source) >= 0) throw new InvalidOperationException("Source already registered.");
        var next = new ILockTargetSource[_sources.Length + 1];
        _sources.CopyTo(next, 0);
        next[^1] = source;
        _sources = next;
    }

    public bool Remove(ILockTargetSource source)
    {
        int i = Array.IndexOf(_sources, source);
        if (i < 0) return false;
        var list = new List<ILockTargetSource>(_sources);
        list.RemoveAt(i);
        _sources = list.ToArray();
        return true;
    }

    public bool TryGetById(int id, out LockCandidate candidate)
    {
        var sources = _sources;
        for (int i = 0; i < sources.Length; i++)
            if (sources[i].TryGetById(id, out candidate)) return true;
        candidate = default;
        return false;
    }

    /// <summary>Total targets across sources.</summary>
    public int Count
    {
        get
        {
            int n = 0;
            foreach (var s in _sources) n += s.Count;
            return n;
        }
    }
}
