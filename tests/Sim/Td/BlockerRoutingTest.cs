namespace Bulwark.Tests.Sim.Td;

using Bulwark.Sim.Flow;
using Bulwark.Sim.Td;
using Bulwark.Tests.Sim.Projectiles;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>
/// F3.5 AC: barricades in the flow field. A static band across the map at z ≈ −30 with a 16 m gap (x −8..8) is the
/// only way from the spawn side (north) to the goal (south): a half wall funnels enemies through the open half, a full
/// seal makes them breach (melee bite it, Spitters shell it), and the broken wall reopens the route (pure).
/// </summary>
[TestSuite]
public class BlockerRoutingTest
{
    private const float GapRowZ = -29f;

    /// <summary>Static rows z ∈ [−32, −28) everywhere except the gap x ∈ [−8, 8).</summary>
    private static void Band(CostField cost)
    {
        var g = cost.Grid;
        for (int j = 0; j < g.Depth; j++)
        {
            float z = g.CenterZ(j);
            if (z < -32f || z >= -28f) continue;
            for (int i = 0; i < g.Width; i++)
            {
                float x = g.CenterX(i);
                if (x >= -8f && x < 8f) continue;
                cost.Static[g.Index(i, j)] = CellKind.Static;
            }
        }
    }

    private static EmplacementSimTest.Rig Make(bool spitters = false) =>
        new(Band, spitters ? new[] { EnemySimTest.Skitter, EnemyProjectilesTest.Spitter } : null);

    private static float MinZ(EmplacementSimTest.Rig rig)
    {
        float min = float.MaxValue;
        for (int k = 0; k < rig.Enemies.Count; k++) min = System.MathF.Min(min, rig.Enemies.Position[rig.Enemies.ActiveSlot(k)].Z);
        return min;
    }

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void BreachCostsReachTheCostField()
    {
        var rig = Make();
        rig.Points.Award(1000, Bulwark.Sim.Td.PointsReason.Debug, 1);
        var wall = rig.Place(rig.BarricadeType, -4, GapRowZ, 1);
        var ac = rig.Place(rig.AutocannonType, 0, -20);
        rig.FinishDeploy();
        var cost = rig.Flow.Cost!;
        var slowness = new float[cost.Grid.CellCount];
        var kind = new byte[cost.Grid.CellCount];
        cost.ComposeInto(slowness, kind);
        AssertThat(slowness[wall.Cells[0]]).IsEqualApprox(1f + 40f / 2f, 1e-4f);
        AssertThat(kind[wall.Cells[0]]).IsEqual(CellKind.Blocker);
        AssertThat(slowness[ac.Cells[0]]).IsEqualApprox(1f + 400f / 2f, 1e-4f);
    }

    [TestCase]
    public void HalfWallFunnelsThroughTheOpenHalf()
    {
        var rig = Make();
        var wall = rig.Place(rig.BarricadeType, -4, GapRowZ, 1); // covers x −8..0
        rig.FinishDeploy();
        for (int i = 0; i < 8; i++) rig.Enemies.Spawn(0, new Vector3(-6 + i * 1.6f, 0, -15));
        int through = 0;
        for (int t = 0; t < 12 * 30 && through < 6; t++)
        {
            rig.Tick();
            through = 0;
            for (int k = 0; k < rig.Enemies.Count; k++)
            {
                int s = rig.Enemies.ActiveSlot(k);
                var p = rig.Enemies.Position[s];
                AssertThat(rig.Enemies.TargetId[s]).IsNotEqual(EmplacementSim.TargetIdBase + wall.Id);
                if (p.Z < -33f) { through++; AssertThat(p.X).IsGreater(-1f); } // came through the open half
            }
        }
        AssertThat(through).IsGreaterEqual(6);
        AssertThat(wall.Hp).IsEqual(3000f);
    }

    [TestCase]
    public void FullSealIsBreachedThenTheRouteReopens()
    {
        var rig = Make();
        var left = rig.Place(rig.BarricadeType, -4, GapRowZ, 1);
        var right = rig.Place(rig.BarricadeType, 4, GapRowZ, 1);
        rig.FinishDeploy();
        for (int i = 0; i < 10; i++) rig.Enemies.Spawn(0, new Vector3(-6 + i * 1.3f, 0, -15));
        int maxOnBlocker = 0;
        for (int t = 0; t < 8 * 30; t++)
        {
            rig.Tick();
            maxOnBlocker = System.Math.Max(maxOnBlocker, rig.Enemies.BlockerAttackers);
            AssertThat(MinZ(rig)).IsGreater(-32f); // sealed: nobody gets through
        }
        AssertThat(maxOnBlocker).IsGreater(3);
        AssertThat(left.Hp + right.Hp).IsLess(6000f); // being bitten
        // Weaken one half so it breaks soon; the field recomputes and they pour through.
        left.Hp = System.MathF.Min(left.Hp, 200f);
        bool broke = false, through = false;
        for (int t = 0; t < 15 * 30 && !through; t++)
        {
            rig.Tick();
            broke |= !left.Alive;
            through |= MinZ(rig) < -34f;
        }
        AssertThat(broke).IsTrue();
        AssertThat(through).IsTrue();
        AssertThat(rig.Flow.Cost!.HasBlocker(EmplacementSim.BlockerIdBase + left.Id)).IsFalse();
    }

    [TestCase]
    public void SpittersShellASealFromRange()
    {
        var rig = Make(spitters: true);
        var left = rig.Place(rig.BarricadeType, -4, GapRowZ, 1);
        var right = rig.Place(rig.BarricadeType, 4, GapRowZ, 1);
        rig.FinishDeploy();
        byte spitter = rig.Enemies.Types.TypeIdOf("enemy.spitter");
        for (int i = 0; i < 6; i++) rig.Enemies.Spawn(spitter, new Vector3(-5 + i * 2f, 0, 8));
        for (int t = 0; t < 14 * 30; t++) rig.Tick();
        AssertThat(rig.Globs.StructureHits).IsGreater(3L);
        AssertThat(left.Hp + right.Hp).IsLess(6000f);
        for (int k = 0; k < rig.Enemies.Count; k++)
        {
            var p = rig.Enemies.Position[rig.Enemies.ActiveSlot(k)];
            AssertThat(p.Z - GapRowZ).IsGreater(15f); // stood off at range, didn't walk up
        }
    }

    [TestCase]
    public void TurretsInThePathAreWalkedAround()
    {
        var rig = new EmplacementSimTest.Rig();
        rig.Points.Award(1000, Bulwark.Sim.Td.PointsReason.Debug, 1);
        var ac = rig.Place(rig.AutocannonType, 0, -30);
        rig.FinishDeploy();
        ac.Hp = 1e9f;
        float hp0 = ac.Hp;
        for (int i = 0; i < 6; i++) rig.Enemies.Spawn(0, new Vector3(-2 + i * 0.8f, 0, -18));
        bool passed = false;
        for (int t = 0; t < 10 * 30; t++)
        {
            rig.Tick();
            for (int k = 0; k < rig.Enemies.Count; k++)
            {
                int s = rig.Enemies.ActiveSlot(k);
                AssertThat(rig.Enemies.TargetId[s]).IsNotEqual(EmplacementSim.TargetIdBase + ac.Id);
                passed |= rig.Enemies.Position[s].Z < -36f;
            }
        }
        AssertThat(ac.Hp).IsEqual(hp0);
        AssertThat(passed || rig.Kills.Count >= 6).IsTrue(); // went around (or the turret got them first)
    }
#pragma warning restore GdUnit0501
}
