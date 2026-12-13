namespace Bulwark.Mech;

using System;
using Godot;

public enum KnockdownPhase : byte
{
    Standing = 0,

    /// <summary>Flung and toppling (the Jolt tumble body drives the mech).</summary>
    Tumbling = 1,

    /// <summary>Lying still, waiting for the get-up.</summary>
    Resting = 2,

    /// <summary>Blending back upright; still no control.</summary>
    GettingUp = 3,
}

/// <summary>
/// Pure knockdown state (F2.8, GDD §3.6). Hits whose impulse reaches <c>MinHitFraction × Stability</c> fill a gauge
/// that drains at <c>Stability / Window</c> per second; at <c>gauge ≥ Stability</c> the mech is knocked down.
/// Lighter hits never count (owner decision 2026-12-13: only heavy hits knock down). No build-up while down or
/// during the immunity after standing. Below the threshold hits only fill the gauge (no knockback).
/// </summary>
public struct MechKnockdown
{
    public KnockdownPhase Phase;
    public float Gauge;

    /// <summary>Impulse-weighted push direction of the hits in the gauge (horizontal, not normalised).</summary>
    public Vector3 HitDir;

    /// <summary>Seconds in the current phase.</summary>
    public float PhaseTime;

    /// <summary>Seconds since knockdown (for the hard cap).</summary>
    public float DownTime;

    public float ImmunityLeft;

    /// <summary>Gauge at the moment of knockdown, as a multiple of Stability (launch strength).</summary>
    public float Overload;

    public readonly bool CanAct => Phase == KnockdownPhase.Standing;

    public readonly bool IsDown => Phase != KnockdownPhase.Standing;

    public readonly float Fraction(float stability) => stability > 0f ? Math.Clamp(Gauge / stability, 0f, 1f) : 0f;

    /// <summary>
    /// Adds one hit. <paramref name="dir"/> is the direction the hit pushes (away from its source). Returns true if
    /// this hit knocked the mech down (the caller starts the tumble).
    /// </summary>
    public static bool AddImpulse(ref MechKnockdown s, float impulse, Vector3 dir, float stability, in KnockdownRules rules)
    {
        if (s.Phase != KnockdownPhase.Standing || s.ImmunityLeft > 0f || stability <= 0f) return false;
        if (impulse <= 0f || impulse < rules.MinHitFraction * stability) return false;
        s.Gauge += impulse;
        var flat = new Vector3(dir.X, 0f, dir.Z);
        if (flat.LengthSquared() > 1e-8f) s.HitDir += flat.Normalized() * impulse;
        if (s.Gauge < stability) return false;
        s.Overload = s.Gauge / stability;
        s.Gauge = 0f;
        s.Phase = KnockdownPhase.Tumbling;
        s.PhaseTime = 0f;
        s.DownTime = 0f;
        return true;
    }

    /// <summary>
    /// Advances timers. <paramref name="bodyResting"/>: the tumble body has settled. Returns the phase it entered
    /// this step (or its current phase).
    /// </summary>
    public static KnockdownPhase Step(ref MechKnockdown s, float dt, bool bodyResting, float stability, in KnockdownRules rules)
    {
        if (s.Gauge > 0f)
        {
            s.Gauge = MathF.Max(0f, s.Gauge - stability / rules.Window * dt);
            if (s.Gauge == 0f) s.HitDir = Vector3.Zero;
        }
        s.PhaseTime += dt;
        switch (s.Phase)
        {
            case KnockdownPhase.Standing:
                if (s.ImmunityLeft > 0f) s.ImmunityLeft = MathF.Max(0f, s.ImmunityLeft - dt);
                break;
            case KnockdownPhase.Tumbling:
                s.DownTime += dt;
                if (bodyResting) Enter(ref s, KnockdownPhase.Resting);
                else if (s.DownTime >= rules.MaxSeconds) Enter(ref s, KnockdownPhase.GettingUp);
                break;
            case KnockdownPhase.Resting:
                s.DownTime += dt;
                if (s.PhaseTime >= rules.RestSeconds || s.DownTime >= rules.MaxSeconds) Enter(ref s, KnockdownPhase.GettingUp);
                break;
            case KnockdownPhase.GettingUp:
                if (s.PhaseTime >= rules.GetUpSeconds)
                {
                    Enter(ref s, KnockdownPhase.Standing);
                    s.ImmunityLeft = rules.ImmunitySeconds;
                }
                break;
        }
        return s.Phase;
    }

    /// <summary>True once Jump/Boost may stand the mech up early (resting long enough).</summary>
    public readonly bool CanGetUpEarly(in KnockdownRules rules) =>
        Phase == KnockdownPhase.Resting && PhaseTime >= rules.EarlyGetUpAfter;

    /// <summary>Starts the get-up early if allowed and the energy can be paid (refused while redlined).</summary>
    public static bool TryEarlyGetUp(ref MechKnockdown s, ref MechEnergy energy, in MechEnergyStats energyStats, in KnockdownRules rules)
    {
        if (!s.CanGetUpEarly(rules)) return false;
        if (rules.EarlyGetUpEnergy > 0f && !energy.TryBurst(rules.EarlyGetUpEnergy, energyStats)) return false;
        Enter(ref s, KnockdownPhase.GettingUp);
        return true;
    }

    private static void Enter(ref MechKnockdown s, KnockdownPhase phase)
    {
        s.Phase = phase;
        s.PhaseTime = 0f;
        if (phase == KnockdownPhase.Standing) s.HitDir = Vector3.Zero;
    }
}
