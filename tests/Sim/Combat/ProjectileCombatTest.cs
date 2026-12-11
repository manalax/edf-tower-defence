namespace Bulwark.Tests.Sim.Combat;

using System;
using System.Linq;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.5: projectiles vs enemy bodies and corpses, kills, splash (pure).</summary>
[TestSuite]
public class ProjectileCombatTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void RaycastEnemiesMatchesBruteForce()
    {
        var rig = new CombatRig(goal: false);
        var rng = new Random(3);
        for (int i = 0; i < 500; i++) rig.Enemies.Spawn(0, new Vector3((float)rng.NextDouble() * 120 - 60, 0, (float)rng.NextDouble() * 120 - 60));
        rig.Enemies.Step(CombatRig.Dt); // build the hash
        for (int r = 0; r < 500; r++)
        {
            var from = new Vector3((float)rng.NextDouble() * 140 - 70, (float)rng.NextDouble() * 6, (float)rng.NextDouble() * 140 - 70);
            var dir = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 0.2f - 0.1f, (float)rng.NextDouble() * 2 - 1).Normalized();
            var to = from + dir * 14f;
            bool hit = rig.Enemies.RaycastEnemies(from, to, out int slot, out float t);
            int best = -1;
            float bestT = float.MaxValue;
            for (int i = 0; i < rig.Enemies.Count; i++)
            {
                int s = rig.Enemies.ActiveSlot(i);
                var seg = to - from;
                if (EnemySim.SegmentSphere(from, seg, seg.Dot(seg), rig.Enemies.Position[s], 0.8f, out float bt) && bt < bestT) { bestT = bt; best = s; }
            }
            AssertThat(hit).IsEqual(best >= 0);
            if (hit) AssertThat(slot).IsEqual(best);
        }
    }

    [TestCase]
    public void MachineGunRoundsKillTheFirstEnemyInLine()
    {
        var rig = new CombatRig(goal: false);
        var a = rig.Enemies.Spawn(0, new Vector3(0, 0, -20));
        var b = rig.Enemies.Spawn(0, new Vector3(0, 0, -23));
        rig.Enemies.Step(CombatRig.Dt);
        float y = rig.Enemies.Position[rig.Enemies.SlotOf(a)].Y;
        rig.Fire(new Vector3(0, y, 0), Vector3.Forward, 45f);
        rig.Resolve();
        AssertThat(rig.Enemies.Hp[rig.Enemies.SlotOf(a)]).IsEqual(15f); // 60 − 45
        AssertThat(rig.Enemies.Hp[rig.Enemies.SlotOf(b)]).IsEqual(60f);
        AssertThat(rig.Enemies.HitFlash[rig.Enemies.SlotOf(a)]).IsGreater(0f);
        rig.Fire(new Vector3(0, y, 0), Vector3.Forward, 45f, owner: 7);
        rig.Resolve();
        AssertThat(rig.Enemies.SlotOf(a)).IsEqual(-1);
        AssertThat(rig.Kills.Count).IsEqual(1);
        AssertThat(rig.Kills[0].NetId).IsEqual(a);
        AssertThat(rig.Kills[0].KillerId).IsEqual(7);
        AssertThat(rig.Kills[0].Velocity.Z).IsLess(-1f); // launched along the shot
        AssertThat(rig.Enemies.Hp[rig.Enemies.SlotOf(b)]).IsEqual(60f);
        AssertThat(rig.Corpses.Count).IsEqual(1); // the kill left a body
    }

    [TestCase]
    public void MissileSplashFallsOffAndSparesTheFar()
    {
        var rig = new CombatRig(goal: false);
        ushort centre = rig.Enemies.Spawn(0, new Vector3(0, 0, -30));
        ushort near = rig.Enemies.Spawn(0, new Vector3(2, 0, -30));
        ushort edge = rig.Enemies.Spawn(0, new Vector3(-3.5f, 0, -30));
        ushort far = rig.Enemies.Spawn(0, new Vector3(7, 0, -30));
        rig.Enemies.Step(CombatRig.Dt);
        float y = rig.Enemies.Position[rig.Enemies.SlotOf(centre)].Y;
        rig.Fire(new Vector3(0, y, -10), Vector3.Forward, 50f, speed: 120f, impulse: 8f, splash: 4f);
        rig.Resolve();
        float Hp(ushort id) => rig.Enemies.SlotOf(id) >= 0 ? rig.Enemies.Hp[rig.Enemies.SlotOf(id)] : 0f;
        AssertThat(Hp(centre)).IsEqual(10f);               // direct hit: 50, no double-count
        AssertThat(Hp(near)).IsBetween(60f - 50f * 0.75f, 60f - 50f * 0.5f);
        AssertThat(Hp(edge)).IsBetween(60f - 50f * 0.55f, 60f - 50f * 0.25f + 0.01f);
        AssertThat(Hp(near)).IsLess(Hp(edge));             // falloff
        AssertThat(Hp(far)).IsEqual(60f);
    }

    [TestCase]
    public void CorpsesStopRoundsAndGib()
    {
        var rig = new CombatRig(goal: false);
        int c = rig.Corpses.Spawn(0, new Vector3(0, 0, -15), Vector3.Zero, 0f);
        ushort behind = rig.Enemies.Spawn(0, new Vector3(0, 0, -20));
        rig.Ticks(20); // corpse settles
        var cp = rig.Corpses.Position[c];
        AssertThat(cp.Y).IsEqualApprox(rig.Ground(cp.X, cp.Z) + 0.25f, 0.02f);
        rig.Fire(new Vector3(0, cp.Y, 0), Vector3.Forward, 45f);
        rig.Resolve();
        AssertThat(rig.Corpses.Hp[c]).IsEqual(45f);
        AssertThat(rig.Corpses.Velocity[c].Z).IsLess(-0.5f); // knocked back along the shot
        AssertThat(rig.Enemies.Hp[rig.Enemies.SlotOf(behind)]).IsEqual(60f); // shielded
        rig.Fire(new Vector3(0, rig.Corpses.Position[c].Y, 0), Vector3.Forward, 45f);
        rig.Resolve();
        AssertThat(rig.Gibs.Count).IsEqual(1);
        AssertThat(rig.Corpses.IsAlive(c)).IsFalse();
    }

    [TestCase]
    public void CombatTickDoesNotAllocate()
    {
        var rig = new CombatRig();
        rig.Enemies.SpawnBurst(0, new Vector3(0, 0, -60), 1000, 20f);
        rig.Ticks(3);
        for (int i = 0; i < 200; i++) rig.Fire(new Vector3(i % 40 - 20, 2, -10), new Vector3(0, -0.05f, -1), 45f);
        rig.Tick(); // warm (first kills, corpses)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 10; k++)
        {
            for (int i = 0; i < 20; i++) rig.Fire(new Vector3(i * 2 - 20, 2, -10), new Vector3(0, -0.05f, -1), 45f);
            rig.Tick();
        }
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(rig.Kills.Count).IsGreater(10);
    }
#pragma warning restore GdUnit0501
}
