namespace Bulwark.Mech;

using System;
using System.Collections.Generic;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>Host-side receiver of a pilot's validated movement intent.</summary>
public interface IMechInputSink
{
    /// <summary>Applies the latest intent. A jump request stays latched until the mech consumes it.</summary>
    void SetIntent(in MechIntent intent);

    /// <summary>Movement tunables (used by the host to validate aim limits).</summary>
    MechMovementStats Stats { get; }

    /// <summary>The mech's world position (used by the host to sanity-check aim points).</summary>
    Vector3 WorldPosition { get; }
}

/// <summary>A player mech that can be Downed (F2.9, GDD §3.7).</summary>
public interface IDownable
{
    bool IsDowned { get; }
}

/// <summary>AP for ally markers (F5.5) from mechs that aren't a <c>MechController</c> (remote proxies, tests).</summary>
public interface IAllyStatus
{
    float AllyAP { get; }
    float AllyMaxAP { get; }
}

/// <summary>A mech whose weapons the host steps once per sim tick.</summary>
public interface IWeaponHost
{
    void StepWeapons(float dt, ProjectilePool pool);
}

/// <summary>Which mech each peer pilots (host side). One mech per peer.</summary>
public sealed class MechRegistry
{
    private readonly Dictionary<int, IMechInputSink> _byPeer = new();

    public int Count => _byPeer.Count;

    public void Register(int peerId, IMechInputSink mech)
    {
        ArgumentNullException.ThrowIfNull(mech);
        if (!_byPeer.TryAdd(peerId, mech))
            throw new InvalidOperationException($"Peer {peerId} already has a mech.");
    }

    /// <summary>Removes the peer's mech if it is <paramref name="mech"/>.</summary>
    public bool Unregister(int peerId, IMechInputSink mech)
    {
        if (!_byPeer.TryGetValue(peerId, out var current) || !ReferenceEquals(current, mech)) return false;
        return _byPeer.Remove(peerId);
    }

    public bool TryGet(int peerId, out IMechInputSink mech) => _byPeer.TryGetValue(peerId, out mech!);

    /// <summary>Same as <see cref="TryGet"/>; reads better at presentation call sites.</summary>
    public bool TryGetMech(int peerId, out IMechInputSink mech) => TryGet(peerId, out mech);

    /// <summary>Peer → mech (struct enumerator; no allocation in foreach).</summary>
    public IReadOnlyDictionary<int, IMechInputSink> ByPeer => _byPeer;

    /// <summary>All registered mechs (struct enumerator; no allocation in foreach).</summary>
    public Dictionary<int, IMechInputSink>.ValueCollection All => _byPeer.Values;
}

/// <summary>Host sim system that fires every mech's weapons once per tick (before projectiles move).</summary>
public sealed class MechWeaponsSystem : Bulwark.Core.ISimTickable
{
    /// <summary>After commands (−1000), before projectiles (+100).</summary>
    public const int TickOrder = 50;

    private readonly MechRegistry _mechs;
    private readonly ProjectilePool _pool;

    public MechWeaponsSystem(MechRegistry mechs, ProjectilePool pool)
    {
        _mechs = mechs ?? throw new ArgumentNullException(nameof(mechs));
        _pool = pool ?? throw new ArgumentNullException(nameof(pool));
    }

    public void SimTick(long tick, float dt)
    {
        foreach (var mech in _mechs.All)
            if (mech is IWeaponHost host) host.StepWeapons(dt, _pool);
    }
}
