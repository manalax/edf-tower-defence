namespace Bulwark.Tests.Mech;

using System;
using System.Linq;
using Bulwark.Mech;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F1.4 AC: stat derivation (GDD §3.2) and the over-weight check (pure, synthetic parts).</summary>
[TestSuite]
public class MechAssemblyTest
{
    private static readonly MechRules Rules = new()
    {
        Gravity = 20f,
        MaxAimLead = 0.8f,
        PitchLimit = 1.0f,
        WeightPenalty = 0.5f,
        RedlineRecoverFraction = 0.3f,
    };

    private static LegsStats Legs(float capacity = 1000f) => new()
    {
        Id = "legs.test",
        Weight = 400f,
        LoadCapacity = capacity,
        Stability = 77f,
        MaxSpeed = 10f,
        Acceleration = 20f,
        Deceleration = 30f,
        TurnRate = 2f,
        JumpVelocity = 7f,
        AirControl = 0.25f,
        MaxSlope = 0.7f,
        BoostSpeed = 20f,
        BoostAcceleration = 40f,
        BoostDrain = 300f,
        QuickBoostSpeed = 25f,
        QuickBoostCost = 250f,
        QuickBoostCooldown = 0.3f,
        LiftAcceleration = 30f,
        MaxLiftSpeed = 6f,
        LiftDrain = 350f,
    };

    private static BodyStats Body(float weight) => new()
    {
        Id = "body.test",
        Weight = weight,
        AP = 5000f,
        KineticArmour = 100f,
        EnergyArmour = 50f,
        EnergyCapacity = 800f,
        EnergyRegen = 200f,
        EnergyRegenDelay = 0.5f,
        LockBoxSize = 0.3f,
        LockRange = 200f,
        MaxLocks = 3,
    };

    private static WeaponStats Weapon(string id, float weight, WeaponSlots slots) =>
        new() { Id = id, Weight = weight, Slots = slots, Damage = 1f, RoundsPerMinute = 60f, MagazineSize = 1, ProjectileSpeed = 100f };

    [TestCase]
    public void LoadExcludesLegsAndTotalIncludesThem()
    {
        var a = MechAssembly.Build(Rules, Legs(), Body(300f),
            rightArm: Weapon("weapon.a", 100f, WeaponSlots.Arms),
            leftArm: Weapon("weapon.b", 50f, WeaponSlots.Arms),
            shoulder: Weapon("weapon.c", 50f, WeaponSlots.Shoulder));
        AssertThat(a.LoadWeight).IsEqual(500f);
        AssertThat(a.TotalWeight).IsEqual(900f);
        AssertThat(a.LoadRatio).IsEqual(0.5f);
        AssertThat(a.Derived.LoadWeight).IsEqual(500f);
        AssertThat(a.Derived.TotalWeight).IsEqual(900f);
    }

    [TestCase]
    public void WeightFactorFollowsGddFormula()
    {
        AssertThat(MechAssembly.Build(Rules, Legs(), Body(0f)).WeightFactor).IsEqual(1f);
        AssertThat(MechAssembly.Build(Rules, Legs(), Body(500f)).WeightFactor).IsEqual(0.75f);
        AssertThat(MechAssembly.Build(Rules, Legs(), Body(1000f)).WeightFactor).IsEqual(0.5f);
        AssertThat(MechAssembly.Build(Rules, Legs(), Body(250f)).WeightFactor).IsEqual(0.875f);
        // Over capacity: the factor bottoms out (and the mech can't launch anyway).
        AssertThat(MechAssembly.Build(Rules, Legs(), Body(2000f)).WeightFactor).IsEqual(0.5f);
    }

    [TestCase]
    public void PenaltyScalesExactlyTheAgreedStats()
    {
        var legs = Legs();
        var m = MechAssembly.Build(Rules, legs, Body(500f)).Movement; // factor 0.75

        // Penalised: top speeds, accelerations, turn rate.
        AssertThat(m.MaxSpeed).IsEqual(legs.MaxSpeed * 0.75f);
        AssertThat(m.Acceleration).IsEqual(legs.Acceleration * 0.75f);
        AssertThat(m.BoostSpeed).IsEqual(legs.BoostSpeed * 0.75f);
        AssertThat(m.BoostAcceleration).IsEqual(legs.BoostAcceleration * 0.75f);
        AssertThat(m.TurnRate).IsEqual(legs.TurnRate * 0.75f);

        // Not penalised.
        AssertThat(m.Deceleration).IsEqual(legs.Deceleration);
        AssertThat(m.QuickBoostSpeed).IsEqual(legs.QuickBoostSpeed);
        AssertThat(m.QuickBoostCost).IsEqual(legs.QuickBoostCost);
        AssertThat(m.JumpVelocity).IsEqual(legs.JumpVelocity);
        AssertThat(m.LiftAcceleration).IsEqual(legs.LiftAcceleration);
        AssertThat(m.MaxLiftSpeed).IsEqual(legs.MaxLiftSpeed);
        AssertThat(m.BoostDrain).IsEqual(legs.BoostDrain);
        AssertThat(m.AirControl).IsEqual(legs.AirControl);

        // Rules pass through.
        AssertThat(m.Gravity).IsEqual(Rules.Gravity);
        AssertThat(m.MaxAimLead).IsEqual(Rules.MaxAimLead);
        AssertThat(m.PitchLimit).IsEqual(Rules.PitchLimit);
    }

    [TestCase]
    public void DerivedStatsComeFromTheRightParts()
    {
        var a = MechAssembly.Build(Rules, Legs(), Body(500f));
        var d = a.Derived;
        AssertThat(d.AP).IsEqual(5000f);
        AssertThat(d.KineticArmour).IsEqual(100f);
        AssertThat(d.EnergyArmour).IsEqual(50f);
        AssertThat(d.EnergyCapacity).IsEqual(800f);
        AssertThat(d.EnergyRegen).IsEqual(200f);
        AssertThat(d.LockBoxSize).IsEqual(0.3f);
        AssertThat(d.LockRange).IsEqual(200f);
        AssertThat(d.MaxLocks).IsEqual(3);
        AssertThat(d.Stability).IsEqual(77f);
        AssertThat(d.LoadCapacity).IsEqual(1000f);
        AssertThat(d.Speed).IsEqual(7.5f);
        AssertThat(d.BoostThrust).IsEqual(15f);
        AssertThat(d.TurnRate).IsEqual(1.5f);

        var e = a.Energy;
        AssertThat(e.Capacity).IsEqual(800f);
        AssertThat(e.Regen).IsEqual(200f);
        AssertThat(e.RegenDelay).IsEqual(0.5f);
        AssertThat(e.RedlineRecoverFraction).IsEqual(0.3f);
    }

    [TestCase]
    public void OverweightCannotLaunch()
    {
        var atCapacity = MechAssembly.Build(Rules, Legs(1000f), Body(900f), shoulder: Weapon("weapon.s", 100f, WeaponSlots.Shoulder));
        AssertThat(atCapacity.IsOverweight).IsFalse();
        AssertThat(atCapacity.CanLaunch).IsTrue();

        var over = MechAssembly.Build(Rules, Legs(1000f), Body(900f), shoulder: Weapon("weapon.s", 100.5f, WeaponSlots.Shoulder));
        AssertThat(over.IsOverweight).IsTrue();
        AssertThat(over.CanLaunch).IsFalse();
        AssertThat(over.Problems.Count).IsEqual(1);
        AssertThat(over.Problems[0].Kind).IsEqual(AssemblyProblemKind.Overweight);
        AssertThat(over.Problems[0].Detail).Contains("1001");
    }

    [TestCase]
    public void LegWeightDoesNotCountTowardLoad()
    {
        var heavyLegs = Legs(1000f) with { Weight = 50_000f };
        var a = MechAssembly.Build(Rules, heavyLegs, Body(1000f));
        AssertThat(a.IsOverweight).IsFalse();
        AssertThat(a.CanLaunch).IsTrue();
    }

    [TestCase]
    public void WeaponsMustFitTheirSlots()
    {
        var armGun = Weapon("weapon.arm", 10f, WeaponSlots.Arms);
        var shoulderGun = Weapon("weapon.shoulder", 10f, WeaponSlots.Shoulder);
        var leftOnly = Weapon("weapon.blade", 10f, WeaponSlots.LeftArm);

        var ok = MechAssembly.Build(Rules, Legs(), Body(100f), rightArm: armGun, leftArm: leftOnly, shoulder: shoulderGun);
        AssertThat(ok.CanLaunch).IsTrue();

        var bad = MechAssembly.Build(Rules, Legs(), Body(100f), rightArm: leftOnly, leftArm: shoulderGun, shoulder: armGun);
        AssertThat(bad.CanLaunch).IsFalse();
        var slots = bad.Problems.Where(p => p.Kind == AssemblyProblemKind.WeaponNotAllowedInSlot).Select(p => p.Slot).ToArray();
        AssertThat(slots).ContainsExactly(MechSlot.RightArm, MechSlot.LeftArm, MechSlot.Shoulder);
    }

    [TestCase]
    public void EmptySlotsAreAllowed()
    {
        var a = MechAssembly.Build(Rules, Legs(), Body(100f));
        AssertThat(a.CanLaunch).IsTrue();
        AssertThat(a.LoadWeight).IsEqual(100f);
    }

    [TestCase]
    public void LegsWithoutCapacityAreRejected()
    {
        AssertThrown(() => MechAssembly.Build(Rules, Legs(0f), Body(1f))).IsInstanceOf<ArgumentException>();
    }
}
