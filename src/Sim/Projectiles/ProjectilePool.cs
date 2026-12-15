namespace Bulwark.Sim.Projectiles;

using System;
using Godot;

/// <summary>Parameters for spawning one projectile.</summary>
public struct ProjectileSpawn
{
    public Vector3 Position;
    public Vector3 Velocity;

    /// <summary>Multiplier on gravity (0 = straight line, 1 = full ballistic).</summary>
    public float GravityFactor;

    /// <summary>Seconds until the projectile expires without hitting anything.</summary>
    public float Lifetime;

    public float Damage;
    public byte DamageType;
    public byte VisualId;
    public int OwnerId;

    /// <summary>Who fired, for the friendly-fire table (F4.5: squads fire NpcAlly rounds). Default Player.</summary>
    public Bulwark.Sim.Combat.CombatantKind Attacker;

    /// <summary>Knockback, m/s for a unit mass (F2.5).</summary>
    public float Impulse;

    /// <summary>Explosion radius, m (0 = no splash).</summary>
    public float SplashRadius;

    /// <summary>
    /// Length of the first integration step in seconds (0 = a full tick). Weapons firing at a sub-tick
    /// time spawn at the muzzle and fly only for the rest of that tick, so spacing stays exact and the
    /// muzzle-to-first-position segment is still collision-tested.
    /// </summary>
    public float FirstStep;

    /// <summary>Lock target to home on (0 = unguided; target IDs are never 0).</summary>
    public int HomingTargetId;

    /// <summary>Max steering, rad/s (homing only).</summary>
    public float TurnRate;

    /// <summary>Proximity-fuse radius around the homing target, m (added to the target's radius).</summary>
    public float ProximityRadius;
}

/// <summary>
/// Struct-of-arrays projectile storage (ARCHITECTURE §6, CLAUDE.md: never a Node per projectile).
/// Fixed capacity, a free list for slots and a dense active list for iteration. Freeing swap-removes
/// from the active list, so iteration order is not stable. Nothing allocates after construction.
/// </summary>
public sealed class ProjectilePool
{
    public readonly Vector3[] Position;
    public readonly Vector3[] PrevPosition;
    public readonly Vector3[] Velocity;
    public readonly float[] GravityFactor;
    public readonly float[] TimeLeft;
    public readonly float[] Damage;
    public readonly byte[] DamageType;
    public readonly byte[] VisualId;
    public readonly int[] OwnerId;

    public readonly Bulwark.Sim.Combat.CombatantKind[] Attacker;
    public readonly float[] FirstStep;
    public readonly int[] HomingTargetId;
    public readonly float[] TurnRate;
    public readonly float[] ProximityRadius;
    public readonly float[] Impulse;
    public readonly float[] SplashRadius;

    private readonly int[] _active;      // dense list of live slot indices
    private readonly int[] _activeIndex; // slot -> position in _active, or -1
    private readonly int[] _free;        // stack of free slots
    private int _freeCount;

    public ProjectilePool(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        Position = new Vector3[capacity];
        PrevPosition = new Vector3[capacity];
        Velocity = new Vector3[capacity];
        GravityFactor = new float[capacity];
        TimeLeft = new float[capacity];
        Damage = new float[capacity];
        DamageType = new byte[capacity];
        VisualId = new byte[capacity];
        OwnerId = new int[capacity];
        Attacker = new Bulwark.Sim.Combat.CombatantKind[capacity];
        FirstStep = new float[capacity];
        HomingTargetId = new int[capacity];
        TurnRate = new float[capacity];
        ProximityRadius = new float[capacity];
        Impulse = new float[capacity];
        SplashRadius = new float[capacity];
        _active = new int[capacity];
        _activeIndex = new int[capacity];
        _free = new int[capacity];
        Clear();
    }

    public int Capacity { get; }

    /// <summary>Live projectiles.</summary>
    public int Count { get; private set; }

    /// <summary>Spawns rejected because the pool was full (debug stat).</summary>
    public long Dropped { get; private set; }

    /// <summary>Slot index of the i-th live projectile (0 ≤ i &lt; <see cref="Count"/>).</summary>
    public int ActiveSlot(int i) => _active[i];

    public bool IsAlive(int slot) => _activeIndex[slot] >= 0;

    /// <returns>The slot, or −1 if the pool is full.</returns>
    public int Spawn(in ProjectileSpawn s)
    {
        if (_freeCount == 0)
        {
            Dropped++;
            return -1;
        }
        int slot = _free[--_freeCount];
        Position[slot] = s.Position;
        PrevPosition[slot] = s.Position;
        Velocity[slot] = s.Velocity;
        GravityFactor[slot] = s.GravityFactor;
        TimeLeft[slot] = s.Lifetime;
        Damage[slot] = s.Damage;
        DamageType[slot] = s.DamageType;
        VisualId[slot] = s.VisualId;
        OwnerId[slot] = s.OwnerId;
        Attacker[slot] = s.Attacker;
        FirstStep[slot] = s.FirstStep;
        HomingTargetId[slot] = s.HomingTargetId;
        TurnRate[slot] = s.TurnRate;
        ProximityRadius[slot] = s.ProximityRadius;
        Impulse[slot] = s.Impulse;
        SplashRadius[slot] = s.SplashRadius;
        _activeIndex[slot] = Count;
        _active[Count++] = slot;
        return slot;
    }

    /// <summary>Frees a live slot. Swap-removes it from the active list.</summary>
    public void Free(int slot)
    {
        int index = _activeIndex[slot];
        if (index < 0) throw new InvalidOperationException($"Projectile slot {slot} is not alive.");
        int last = _active[--Count];
        _active[index] = last;
        _activeIndex[last] = index;
        _activeIndex[slot] = -1;
        _free[_freeCount++] = slot;
    }

    public void Clear()
    {
        Count = 0;
        _freeCount = Capacity;
        for (int i = 0; i < Capacity; i++)
        {
            _free[i] = Capacity - 1 - i; // pop order 0, 1, 2, … for readable debugging
            _activeIndex[i] = -1;
        }
    }
}
