namespace Bulwark.Mech;

using System;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

/// <summary>What the FCS needs from the mech each tick.</summary>
public struct FcsInput
{
    /// <summary>FCS origin: the mech's head-camera point.</summary>
    public Vector3 Head;

    public float AimYaw;
    public float AimPitch;

    /// <summary>Lock-cycle button pressed since the last step (edge).</summary>
    public bool CycleLock;
}

/// <summary>
/// Fire control system (F1.6, GDD §3.4), host-side and pure. Each tick it:
/// <list type="number">
/// <item>finds targets inside the lock box: a square screen-space box evaluated as an angular frustum from
/// the head along the aim (half-extent <c>atan(LockBoxSize·tan(refFov/2))</c>), within lock range;</item>
/// <item>keeps a sticky <b>primary</b> (soft-lock) target, which arm weapons lead with
/// <see cref="InterceptPoint"/>; the cycle button moves it left-to-right through the box;</item>
/// <item>accumulates <b>multi-locks</b> for a lock-on shoulder weapon, one per <c>LockTimePerLock</c>,
/// round-robin over the box's targets, up to <c>min(weapon, body)</c> max locks.</item>
/// </list>
/// Targets need line of sight (heightfield + static props). Losing a target keeps its lock for a short
/// grace period so locks don't flicker at the box edge. Allocation-free per step.
/// </summary>
public sealed class MechFcs
{
    public const int MaxCandidates = 64;
    public const int MaxLockSlots = 16;
    public const float DefaultReferenceFovDegrees = 80f;
    public const float DefaultGrace = 0.25f;

    private readonly int[] _candId = new int[MaxCandidates];
    private readonly float[] _candX = new float[MaxCandidates];
    private readonly float[] _candScore = new float[MaxCandidates];
    private readonly Vector3[] _candPos = new Vector3[MaxCandidates];
    private readonly Vector3[] _candVel = new Vector3[MaxCandidates];
    private readonly sbyte[] _candLos = new sbyte[MaxCandidates]; // -1 unknown, 0 blocked, 1 clear
    private readonly int[] _byScore = new int[MaxCandidates];

    private readonly int[] _lockId = new int[MaxLockSlots];
    private readonly int[] _lockCount = new int[MaxLockSlots];
    private readonly float[] _lockMissing = new float[MaxLockSlots];

    private readonly float _rangeSq;
    private readonly WeaponStats? _lockWeapon;
    private float _primaryMissing;
    private float _lockTimer;
    private int _roundRobin;

    public MechFcs(float lockBoxSize, float lockRange, int bodyMaxLocks, WeaponStats? shoulder,
        float referenceFovDegrees = DefaultReferenceFovDegrees, float grace = DefaultGrace)
    {
        if (!(lockBoxSize > 0f)) throw new ArgumentOutOfRangeException(nameof(lockBoxSize));
        TanHalf = lockBoxSize * MathF.Tan(Mathf.DegToRad(referenceFovDegrees) * 0.5f);
        LockRange = lockRange;
        _rangeSq = lockRange * lockRange;
        Grace = grace;
        _lockWeapon = shoulder is { LockOn: true, LockTimePerLock: > 0f } ? shoulder : null;
        MaxLocks = _lockWeapon is { } w ? Math.Max(0, Math.Min(w.MaxLocks, bodyMaxLocks)) : 0;
    }

    /// <summary>tan of the lock box half-angle.</summary>
    public float TanHalf { get; }

    public float HalfAngle => MathF.Atan(TanHalf);

    public float LockRange { get; }

    public float Grace { get; }

    /// <summary>Multi-lock cap (0 = no lock-on weapon).</summary>
    public int MaxLocks { get; }

    /// <summary>Soft-lock target ID, or −1.</summary>
    public int PrimaryId { get; private set; } = -1;

    /// <summary>Targets inside the lock box last step (capped at <see cref="MaxCandidates"/>).</summary>
    public int CandidateCount { get; private set; }

    /// <summary>Accumulated multi-locks across all targets.</summary>
    public int TotalLocks { get; private set; }

    public int LockSlotCount { get; private set; }

    public int LockSlotTarget(int slot) => _lockId[slot];

    public int LockSlotLocks(int slot) => _lockCount[slot];

    /// <summary>Locks on a given target (0 if none).</summary>
    public int LocksOn(int targetId)
    {
        for (int i = 0; i < LockSlotCount; i++)
            if (_lockId[i] == targetId) return _lockCount[i];
        return 0;
    }

    /// <summary>Consumes all multi-locks (missile launch, F1.7).</summary>
    public void ClearLocks()
    {
        LockSlotCount = 0;
        TotalLocks = 0;
        _lockTimer = 0f;
    }

    public void Step(in FcsInput input, TargetRegistry targets, SimWorld? world, float dt)
    {
        var basis = Basis.FromEuler(new Vector3(input.AimPitch, input.AimYaw, 0f));
        var forward = basis * Vector3.Forward;
        var right = basis * Vector3.Right;
        var up = basis * Vector3.Up;

        Gather(input.Head, forward, right, up, targets);
        UpdatePrimary(input, world, dt);
        UpdateLocks(input.Head, world, dt);
    }

    private void Gather(Vector3 head, Vector3 forward, Vector3 right, Vector3 up, TargetRegistry targets)
    {
        int count = 0;
        int worst = -1;
        for (int s = 0; s < targets.SourceCount; s++)
        {
            var source = targets.Source(s);
            int n = source.Count;
            for (int i = 0; i < n; i++)
            {
                source.Get(i, out var c);
                var d = c.Position - head;
                float z = d.Dot(forward);
                if (z <= 0f || d.LengthSquared() > _rangeSq) continue;
                float x = d.Dot(right) / z, y = d.Dot(up) / z;
                if (MathF.Abs(x) > TanHalf || MathF.Abs(y) > TanHalf) continue;
                float score = x * x + y * y;

                int slot;
                if (count < MaxCandidates) slot = count++;
                else
                {
                    if (worst < 0) worst = WorstCandidate(count);
                    if (score >= _candScore[worst]) continue;
                    slot = worst;
                    worst = -1;
                }
                _candId[slot] = c.Id;
                _candX[slot] = x;
                _candScore[slot] = score;
                _candPos[slot] = c.Position;
                _candVel[slot] = c.Velocity;
                _candLos[slot] = -1;
            }
        }
        CandidateCount = count;

        // Indices sorted by score (insertion sort; ≤ 64 entries).
        for (int i = 0; i < count; i++)
        {
            int v = i, j = i - 1;
            while (j >= 0 && _candScore[_byScore[j]] > _candScore[v]) { _byScore[j + 1] = _byScore[j]; j--; }
            _byScore[j + 1] = v;
        }
    }

    private int WorstCandidate(int count)
    {
        int worst = 0;
        for (int i = 1; i < count; i++)
            if (_candScore[i] > _candScore[worst]) worst = i;
        return worst;
    }

    private int FindCandidate(int id)
    {
        for (int i = 0; i < CandidateCount; i++)
            if (_candId[i] == id) return i;
        return -1;
    }

    private bool Visible(int cand, Vector3 head, SimWorld? world)
    {
        if (_candLos[cand] < 0) _candLos[cand] = (sbyte)(HasLineOfSight(head, _candPos[cand], world) ? 1 : 0);
        return _candLos[cand] == 1;
    }

    /// <summary>True if nothing in the world blocks head → target (stops 1 m short of the target centre).</summary>
    public static bool HasLineOfSight(Vector3 head, Vector3 target, SimWorld? world)
    {
        if (world is null) return true;
        var d = target - head;
        float len = d.Length();
        if (len < 1f) return true;
        var end = head + d * ((len - 1f) / len);
        if (world.HeightField is { } hf && hf.IntersectSegment(head, end, out _)) return false;
        if (world.Statics is { } st && st.Raycast(head, end, out _, out _)) return false;
        return true;
    }

    private void UpdatePrimary(in FcsInput input, SimWorld? world, float dt)
    {
        int current = PrimaryId >= 0 ? FindCandidate(PrimaryId) : -1;
        bool valid = current >= 0 && Visible(current, input.Head, world);

        if (input.CycleLock && CandidateCount > 0)
        {
            int next = NextToTheRight(valid ? _candX[current] : float.NegativeInfinity, input.Head, world, exclude: valid ? current : -1);
            if (next >= 0)
            {
                PrimaryId = _candId[next];
                _primaryMissing = 0f;
                return;
            }
        }

        if (valid)
        {
            _primaryMissing = 0f;
            return;
        }
        if (PrimaryId >= 0)
        {
            _primaryMissing += dt;
            if (_primaryMissing <= Grace) return;
            PrimaryId = -1;
        }
        for (int k = 0; k < CandidateCount; k++)
        {
            int c = _byScore[k];
            if (!Visible(c, input.Head, world)) continue;
            PrimaryId = _candId[c];
            _primaryMissing = 0f;
            return;
        }
    }

    /// <summary>Visible candidate with the smallest box-x greater than <paramref name="fromX"/>, wrapping to the leftmost.</summary>
    private int NextToTheRight(float fromX, Vector3 head, SimWorld? world, int exclude)
    {
        int best = -1, leftmost = -1;
        for (int i = 0; i < CandidateCount; i++)
        {
            if (i == exclude || !Visible(i, head, world)) continue;
            if (_candX[i] > fromX && (best < 0 || _candX[i] < _candX[best])) best = i;
            if (leftmost < 0 || _candX[i] < _candX[leftmost]) leftmost = i;
        }
        return best >= 0 ? best : leftmost;
    }

    private void UpdateLocks(Vector3 head, SimWorld? world, float dt)
    {
        if (MaxLocks == 0) return;

        // Age existing locks; drop ones whose target has been out of the box/LOS beyond the grace.
        for (int i = LockSlotCount - 1; i >= 0; i--)
        {
            int c = FindCandidate(_lockId[i]);
            if (c >= 0 && Visible(c, head, world))
            {
                _lockMissing[i] = 0f;
                continue;
            }
            _lockMissing[i] += dt;
            if (_lockMissing[i] <= Grace) continue;
            TotalLocks -= _lockCount[i];
            int last = --LockSlotCount;
            _lockId[i] = _lockId[last];
            _lockCount[i] = _lockCount[last];
            _lockMissing[i] = _lockMissing[last];
        }

        int visible = 0;
        for (int k = 0; k < CandidateCount; k++)
            if (Visible(_byScore[k], head, world)) visible++;
        if (visible == 0 || TotalLocks >= MaxLocks)
        {
            _lockTimer = 0f;
            return;
        }

        float lockTime = _lockWeapon!.Value.LockTimePerLock;
        _lockTimer += dt;
        while (_lockTimer >= lockTime && TotalLocks < MaxLocks)
        {
            _lockTimer -= lockTime;
            int target = NthVisible(_roundRobin++ % visible, head, world);
            AddLock(_candId[target]);
        }
    }

    private int NthVisible(int n, Vector3 head, SimWorld? world)
    {
        for (int k = 0; k < CandidateCount; k++)
        {
            int c = _byScore[k];
            if (!Visible(c, head, world)) continue;
            if (n-- == 0) return c;
        }
        return _byScore[0];
    }

    private void AddLock(int targetId)
    {
        for (int i = 0; i < LockSlotCount; i++)
        {
            if (_lockId[i] != targetId) continue;
            _lockCount[i]++;
            TotalLocks++;
            return;
        }
        if (LockSlotCount == MaxLockSlots) return;
        _lockId[LockSlotCount] = targetId;
        _lockCount[LockSlotCount] = 1;
        _lockMissing[LockSlotCount] = 0f;
        LockSlotCount++;
        TotalLocks++;
    }

    /// <summary>The primary target's current state, if any.</summary>
    public bool TryGetPrimary(TargetRegistry targets, out LockCandidate target)
    {
        if (PrimaryId >= 0 && targets.TryGetById(PrimaryId, out target)) return true;
        target = default;
        return false;
    }

    /// <summary>
    /// Where a projectile fired now from <paramref name="shooter"/> at <paramref name="speed"/> meets a target
    /// moving at constant velocity: smallest positive t with |P + V·t − S| = s·t. Unreachable → current position.
    /// </summary>
    public static Vector3 InterceptPoint(Vector3 shooter, Vector3 targetPos, Vector3 targetVel, float speed)
    {
        var d = targetPos - shooter;
        float a = targetVel.Dot(targetVel) - speed * speed;
        float b = 2f * d.Dot(targetVel);
        float c = d.Dot(d);
        float t;
        if (MathF.Abs(a) < 1e-6f)
        {
            if (MathF.Abs(b) < 1e-6f) return targetPos;
            t = -c / b;
        }
        else
        {
            float disc = b * b - 4f * a * c;
            if (disc < 0f) return targetPos;
            float sq = MathF.Sqrt(disc);
            float t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
            t = t1 > 0f && (t2 <= 0f || t1 < t2) ? t1 : t2;
        }
        return t > 0f ? targetPos + targetVel * t : targetPos;
    }
}
