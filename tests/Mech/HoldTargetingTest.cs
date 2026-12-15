namespace Bulwark.Tests.Mech;

using Bulwark.Mech;
using Bulwark.Tests.Sim.Combat;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F4.2: Hold mode target choice and the energy floor (pure).</summary>
[TestSuite]
public class HoldTargetingTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void NearestFirstButAttackersOutrankAndRangeAndLineOfSightApply()
    {
        var rig = new CombatRig(goal: false);
        var head = new Vector3(0, 3, 0);
        ushort far = rig.Enemies.Spawn(0, new Vector3(0, 0, -30));
        ushort near = rig.Enemies.Spawn(0, new Vector3(10, 0, 0));
        ushort outOfRange = rig.Enemies.Spawn(0, new Vector3(-90, 0, 0));
        rig.Enemies.Step(CombatRig.Dt); // hash
        var scratch = new int[512];
        int pick = HoldTargeting.Pick(rig.Enemies, head, 60f, 1, null, scratch);
        AssertThat(rig.Enemies.NetId[pick]).IsEqual(near);

        // The far one is attacking this mech (target id 1): it outranks the nearer one.
        rig.Enemies.TargetId[rig.Enemies.SlotOf(far)] = 1;
        pick = HoldTargeting.Pick(rig.Enemies, head, 60f, 1, null, scratch);
        AssertThat(rig.Enemies.NetId[pick]).IsEqual(far);

        // Its line is blocked: take the next one.
        var farPos = rig.Enemies.Position[rig.Enemies.SlotOf(far)];
        pick = HoldTargeting.Pick(rig.Enemies, head, 60f, 1, (a, b) => b.DistanceTo(farPos) > 1f, scratch);
        AssertThat(rig.Enemies.NetId[pick]).IsEqual(near);

        // Nobody in range / everything blocked.
        AssertThat(HoldTargeting.Pick(rig.Enemies, head, 5f, 1, null, scratch)).IsEqual(-1);
        AssertThat(HoldTargeting.Pick(rig.Enemies, head, 200f, 1, (a, b) => false, scratch)).IsEqual(-1);
        AssertThat(rig.Enemies.SlotOf(outOfRange)).IsGreaterEqual(0);
    }

    [TestCase]
    public void EnergyWeaponsKeepAboveTheFloor()
    {
        AssertThat(HoldTargeting.CanFireEnergy(0.41f)).IsTrue();
        AssertThat(HoldTargeting.CanFireEnergy(0.4f)).IsFalse();
        AssertThat(HoldTargeting.CanFireEnergy(0.1f)).IsFalse();
    }
#pragma warning restore GdUnit0501
}
