namespace Bulwark.Mech;

using System;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Hold mode target choice (F4.2, GDD §5.2): within lock range, enemies attacking this mech first, then the nearest;
/// the first candidate with a clear line wins (lines checked for the best few only). Pure.
/// </summary>
public static class HoldTargeting
{
    /// <summary>Energy weapons fire in Hold only above this energy fraction (never self-redline).</summary>
    public const float EnergyFloor = 0.4f;

    /// <summary>At most this many line-of-sight checks per pick.</summary>
    public const int MaxLineChecks = 8;

    public static bool CanFireEnergy(float energyFraction) => energyFraction > EnergyFloor;

    /// <param name="mechTargetId">The mech's aggro target id: enemies whose <c>TargetId</c> equals it are attacking it.</param>
    /// <param name="clear">Line-of-sight test (from, to) → true if unobstructed; null = always clear.</param>
    /// <param name="scratch">Work buffer for the radius query (≥ a few hundred).</param>
    public static int Pick(EnemySim enemies, Vector3 head, float range, int mechTargetId, Func<Vector3, Vector3, bool>? clear, Span<int> scratch)
    {
        int n = enemies.EnemiesInRadius(head, range, scratch);
        Span<int> best = stackalloc int[MaxLineChecks];
        Span<float> score = stackalloc float[MaxLineChecks];
        int m = 0;
        for (int k = 0; k < n; k++)
        {
            int s = scratch[k];
            if (!enemies.IsAlive(s)) continue;
            var p = enemies.Position[s];
            float dx = p.X - head.X, dz = p.Z - head.Z;
            float sc = dx * dx + dz * dz;
            if (enemies.TargetId[s] == mechTargetId) sc -= 1e7f; // attackers outrank everyone
            // Insert into the sorted top-N.
            int pos = m < MaxLineChecks ? m : MaxLineChecks;
            while (pos > 0 && score[pos - 1] > sc)
            {
                if (pos < MaxLineChecks) { best[pos] = best[pos - 1]; score[pos] = score[pos - 1]; }
                pos--;
            }
            if (pos < MaxLineChecks)
            {
                best[pos] = s;
                score[pos] = sc;
                if (m < MaxLineChecks) m++;
            }
        }
        for (int k = 0; k < m; k++)
        {
            int s = best[k];
            if (clear is null || clear(head, enemies.Position[s] + new Vector3(0f, 0.5f, 0f))) return s;
        }
        return -1;
    }
}
