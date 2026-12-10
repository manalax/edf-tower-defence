namespace Bulwark.Sim.Targets;

using System;
using Bulwark.Core;
using Godot;

/// <summary>
/// Training dummies for FCS/weapon testing (F1.6): a few lockable targets that stand still or ping-pong
/// along an axis. Pure sim state, stepped at 30 Hz; presentation reads <see cref="Position"/>/<see cref="PrevPosition"/>.
/// Not hittable yet (projectile-vs-target damage arrives with enemies in F2.5).
/// </summary>
public sealed class DummyTargets : ILockTargetSource, ISimTickable
{
    /// <summary>Clock order: early, so targets have moved before the FCS and weapons look at them.</summary>
    public const int TickOrder = -500;

    public const int IdBase = 1_000_000;

    private const int MaxDummies = 32;

    public readonly Vector3[] Position = new Vector3[MaxDummies];
    public readonly Vector3[] PrevPosition = new Vector3[MaxDummies];
    public readonly Vector3[] Velocity = new Vector3[MaxDummies];
    private readonly Vector3[] _origin = new Vector3[MaxDummies];
    private readonly Vector3[] _axis = new Vector3[MaxDummies];
    private readonly float[] _speed = new float[MaxDummies];
    private readonly float[] _halfSpan = new float[MaxDummies];
    private readonly float[] _offset = new float[MaxDummies];
    private readonly float[] _direction = new float[MaxDummies];
    private readonly float[] _radius = new float[MaxDummies];

    public int Count { get; private set; }

    public static int IdOf(int index) => IdBase + index;

    /// <summary>Adds a dummy. <paramref name="speed"/> 0 = static; otherwise it ping-pongs ±<paramref name="halfSpan"/> along <paramref name="axis"/>.</summary>
    /// <returns>The dummy's index.</returns>
    public int Add(Vector3 origin, Vector3 axis = default, float speed = 0f, float halfSpan = 0f, float radius = 1.2f)
    {
        if (Count == MaxDummies) throw new InvalidOperationException("Too many dummies.");
        int i = Count++;
        _origin[i] = origin;
        _axis[i] = axis == Vector3.Zero ? Vector3.Right : axis.Normalized();
        _speed[i] = MathF.Max(0f, speed);
        _halfSpan[i] = MathF.Max(0f, halfSpan);
        _offset[i] = 0f;
        _direction[i] = 1f;
        _radius[i] = radius;
        Position[i] = PrevPosition[i] = origin;
        Velocity[i] = Vector3.Zero;
        return i;
    }

    public void Clear() => Count = 0;

    public void SimTick(long tick, float dt) => Step(dt);

    public void Step(float dt)
    {
        for (int i = 0; i < Count; i++)
        {
            PrevPosition[i] = Position[i];
            if (_speed[i] <= 0f || _halfSpan[i] <= 0f)
            {
                Velocity[i] = Vector3.Zero;
                continue;
            }
            float o = _offset[i] + _direction[i] * _speed[i] * dt;
            if (o > _halfSpan[i]) { o = 2f * _halfSpan[i] - o; _direction[i] = -1f; }
            else if (o < -_halfSpan[i]) { o = -2f * _halfSpan[i] - o; _direction[i] = 1f; }
            _offset[i] = o;
            Position[i] = _origin[i] + _axis[i] * o;
            Velocity[i] = _axis[i] * (_speed[i] * _direction[i]);
        }
    }

    public void Get(int index, out LockCandidate candidate) => candidate = new LockCandidate
    {
        Id = IdOf(index),
        Position = Position[index],
        Velocity = Velocity[index],
        Radius = _radius[index],
    };

    public bool TryGetById(int id, out LockCandidate candidate)
    {
        int index = id - IdBase;
        if (index >= 0 && index < Count)
        {
            Get(index, out candidate);
            return true;
        }
        candidate = default;
        return false;
    }
}
