namespace Bulwark.Mech;

using System;

/// <summary>
/// Energy tunables (GDD §3.1). The game derives these from the Body part via <see cref="MechAssembly"/>;
/// <see cref="Default"/> is only a fixed reference for pure tests.
/// </summary>
public readonly record struct MechEnergyStats
{
    public float Capacity { get; init; }

    /// <summary>Regeneration per second once the regen delay has passed.</summary>
    public float Regen { get; init; }

    /// <summary>Seconds after the last energy use before regeneration starts.</summary>
    public float RegenDelay { get; init; }

    /// <summary>Redline clears once energy is back to this fraction of capacity (GDD §3.1: 30%, tune).</summary>
    public float RedlineRecoverFraction { get; init; }

    public static MechEnergyStats Default { get; } = new()
    {
        Capacity = 1000f,
        Regen = 400f,
        RegenDelay = 0.4f,
        RedlineRecoverFraction = 0.30f,
    };
}

/// <summary>
/// A mech's energy pool (host sim state). Boosting drains it continuously, quick-boost and (from F1.7)
/// energy weapons take bursts. Hitting zero <b>redlines</b> the mech: no boost and no energy use at all
/// until energy regenerates back to <see cref="MechEnergyStats.RedlineRecoverFraction"/> of capacity.
/// </summary>
public struct MechEnergy
{
    public float Current;
    public bool Redlined;

    /// <summary>Seconds until regeneration resumes.</summary>
    public float RegenDelayLeft;

    public static MechEnergy Full(in MechEnergyStats stats) => new() { Current = stats.Capacity };

    public readonly float Fraction(in MechEnergyStats stats) => stats.Capacity > 0 ? Current / stats.Capacity : 0f;

    /// <summary>Continuous use (e.g. <c>rate · dt</c>). Fails while redlined. Draining to zero redlines.</summary>
    public bool TryDrain(float amount, in MechEnergyStats stats)
    {
        if (Redlined || amount < 0f) return false;
        Use(amount, stats);
        return true;
    }

    /// <summary>
    /// One-off cost (quick-boost, energy weapon shot). Allowed whenever not redlined and above zero;
    /// a cost larger than what is left empties the pool and redlines.
    /// </summary>
    public bool TryBurst(float cost, in MechEnergyStats stats)
    {
        if (Redlined || Current <= 0f || cost < 0f) return false;
        Use(cost, stats);
        return true;
    }

    /// <summary>Regeneration and redline recovery. Call once per step after any use.</summary>
    public void Update(float dt, in MechEnergyStats stats)
    {
        if (RegenDelayLeft > 0f)
        {
            RegenDelayLeft = MathF.Max(0f, RegenDelayLeft - dt);
            return;
        }
        Current = MathF.Min(stats.Capacity, Current + stats.Regen * dt);
        if (Redlined && Current >= stats.Capacity * stats.RedlineRecoverFraction)
            Redlined = false;
    }

    private void Use(float amount, in MechEnergyStats stats)
    {
        Current -= amount;
        RegenDelayLeft = stats.RegenDelay;
        if (Current <= 0f)
        {
            Current = 0f;
            Redlined = true;
        }
    }
}
