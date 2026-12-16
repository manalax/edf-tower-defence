namespace Bulwark.Sim.Pings;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net.Commands;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Godot;

/// <summary>Ping kinds (F4.7, GDD §5.1). Fixed set: no free text.</summary>
public enum PingType : byte
{
    Attention = 0,
    Attack = 1,
    Defend = 2,
    Help = 3,
    BuildHere = 4,
}

/// <summary>Ping tunables (<c>data/rules/ping_rules.tres</c>).</summary>
public sealed class PingRules
{
    public float Lifetime = 8f;
    public int PerPlayerCap = 3;
    public float MinInterval = 0.5f;
    public float KilledFade = 1.5f;

    public static PingRules Default => new();
}

public sealed class Ping
{
    public int Id;
    public int Owner;
    public PingType Type;
    public Vector3 Point;
    /// <summary>The enemy this ping follows (0 = none).</summary>
    public ushort EnemyNetId;
    /// <summary>True once its enemy died: the ping stays at the death spot and fades early.</summary>
    public bool Killed;
    public float Age;
    public float Life;
}

public readonly record struct PingPlaced(int Id, int Owner, PingType Type, Vector3 Point, ushort EnemyNetId);

public enum PingRemoveReason : byte { Expired, Replaced, Removed, Reset }

public readonly record struct PingRemoved(int Id, PingRemoveReason Reason);

/// <summary>
/// Host-side pings (F4.7): attention markers players place from the mech or Command View. Pings on an
/// enemy follow it as Attack and detach (killed, short fade) when it dies. Per-player cap (oldest replaced)
/// and rate limit; pings expire after <see cref="PingRules.Lifetime"/>.
/// </summary>
public sealed class PingSim : ISimTickable
{
    public const int TickOrder = -330;
    public const int PingTypeCount = 5;

    private readonly SimWorld _world;
    private readonly EventBus? _events;
    private readonly List<Ping> _pings = new(16);
    private readonly Dictionary<int, double> _lastPingTime = new();
    private double _time;
    private int _nextId = 1;

    public PingRules Rules { get; }

    /// <summary>Optional: resolves attached pings. Null = pings never attach.</summary>
    public EnemySim? Enemies { get; set; }

    public PingSim(SimWorld world, EventBus? events, PingRules? rules = null)
    {
        _world = world;
        _events = events;
        Rules = rules ?? PingRules.Default;
    }

    public IReadOnlyList<Ping> Pings => _pings;

    public RejectReason CheckPlace(int owner, PingType type, Vector3 point)
    {
        if ((byte)type >= PingTypeCount) return RejectReason.InvalidArgument;
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) return RejectReason.InvalidArgument;
        if (_world.HeightField is { } hf && !hf.Contains(point.X, point.Z)) return RejectReason.InvalidPlacement;
        if (_lastPingTime.TryGetValue(owner, out var last) && _time - last < Rules.MinInterval - 1e-4) return RejectReason.RateLimited;
        return RejectReason.None;
    }

    /// <summary>Places a ping (validated by <see cref="CheckPlace"/>). A live enemy NetId attaches it as Attack.</summary>
    public Ping Place(int owner, PingType type, Vector3 point, ushort enemyNetId)
    {
        if (enemyNetId != 0 && (Enemies is not { } e || e.SlotOf(enemyNetId) < 0)) enemyNetId = 0;
        if (enemyNetId != 0)
        {
            type = PingType.Attack;
            point = Enemies!.Position[Enemies.SlotOf(enemyNetId)];
        }

        int mine = 0, oldest = -1;
        for (int i = 0; i < _pings.Count; i++)
        {
            if (_pings[i].Owner != owner) continue;
            mine++;
            if (oldest < 0 || _pings[i].Age > _pings[oldest].Age) oldest = i;
        }
        if (mine >= Rules.PerPlayerCap && oldest >= 0) RemoveAt(oldest, PingRemoveReason.Replaced);

        var p = new Ping { Id = _nextId++, Owner = owner, Type = type, Point = point, EnemyNetId = enemyNetId, Life = Rules.Lifetime };
        _pings.Add(p);
        _lastPingTime[owner] = _time;
        _events?.Publish(new PingPlaced(p.Id, owner, type, point, enemyNetId));
        return p;
    }

    public RejectReason CheckRemove(int id, int sender)
    {
        var p = Find(id);
        if (p is null) return RejectReason.InvalidTarget;
        return p.Owner == sender ? RejectReason.None : RejectReason.NotOwner;
    }

    public void Remove(int id)
    {
        for (int i = 0; i < _pings.Count; i++)
            if (_pings[i].Id == id) { RemoveAt(i, PingRemoveReason.Removed); return; }
    }

    public Ping? Find(int id)
    {
        for (int i = 0; i < _pings.Count; i++) if (_pings[i].Id == id) return _pings[i];
        return null;
    }

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        _time += dt;
        for (int i = _pings.Count - 1; i >= 0; i--)
        {
            var p = _pings[i];
            p.Age += dt;
            if (p.EnemyNetId != 0)
            {
                int s = Enemies?.SlotOf(p.EnemyNetId) ?? -1;
                if (s >= 0) p.Point = Enemies!.Position[s];
                else
                {
                    p.EnemyNetId = 0;
                    p.Killed = true;
                    p.Life = System.MathF.Min(p.Life, p.Age + Rules.KilledFade);
                }
            }
            if (p.Age >= p.Life) RemoveAt(i, PingRemoveReason.Expired);
        }
    }

    public void Reset()
    {
        for (int i = _pings.Count - 1; i >= 0; i--) RemoveAt(i, PingRemoveReason.Reset);
        _lastPingTime.Clear();
    }

    private void RemoveAt(int i, PingRemoveReason reason)
    {
        int id = _pings[i].Id;
        _pings.RemoveAt(i);
        _events?.Publish(new PingRemoved(id, reason));
    }
}
