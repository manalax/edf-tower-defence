namespace Bulwark.Tests.Sim.Flow;

using Bulwark.Sim.Flow;

internal static class FlowTestUtil
{
    /// <summary>Solves a cost field synchronously (no service, no thread).</summary>
    public static FlowFieldSnapshot Solve(CostField cost, float gx, float gz, float radius)
    {
        var solver = new FlowSolver(cost.Grid);
        var snap = new FlowFieldSnapshot(cost.Grid);
        cost.ComposeInto(solver.Slowness, snap.Kind);
        solver.Solve(snap, gx, gz, radius);
        return snap;
    }

    /// <summary>Follows the direction field from (x, z) in small steps with EnemySim's slide collision; returns
    /// path length (∞ if it never reaches within <paramref name="arrive"/> of the goal, e.g. stuck on a wall)
    /// and whether it ever ended a step inside a solid cell.</summary>
    public static (float Length, bool HitSolid) Trace(FlowFieldSnapshot f, float x, float z, float gx, float gz, float arrive, int maxSteps = 20000)
    {
        const float step = 0.25f;
        float length = 0f;
        bool hit = false;
        for (int k = 0; k < maxSteps; k++)
        {
            float dx = gx - x, dz = gz - z;
            if (dx * dx + dz * dz <= arrive * arrive) return (length, hit);
            if (!f.SampleDirection(x, z, out float ux, out float uz))
            {
                float inv = 1f / System.MathF.Sqrt(dx * dx + dz * dz);
                ux = dx * inv;
                uz = dz * inv;
            }
            // Same per-axis slide rule as EnemySim: never step into a solid cell.
            float nx = x + ux * step, nz = z + uz * step;
            if (!f.IsSolidAt(nx, z)) x = nx;
            if (!f.IsSolidAt(x, nz)) z = nz;
            length += step;
            if (f.IsSolidAt(x, z)) hit = true;
        }
        return (float.PositiveInfinity, hit);
    }
}
