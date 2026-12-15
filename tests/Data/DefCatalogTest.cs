namespace Bulwark.Tests.Data;

using System.Collections.Generic;
using System.Linq;
using Bulwark.Data;
using Bulwark.Mech;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F1.4: the shipped .tres content loads, validates and assembles.</summary>
[TestSuite]
[RequireGodotRuntime]
public class DefCatalogTest
{
    private static DefCatalog Load() => DefCatalog.LoadFromFolders(DefCatalog.DefaultFolders);

    [TestCase]
    public void ShippedDefsLoadAndValidate()
    {
        var catalog = Load();
        AssertThat(catalog.Errors).IsEmpty();
        var ids = new[]
        {
            "legs.biped_strider", "legs.tank_bastion", "body.medium_warden",
            "weapon.assault_rifle", "weapon.multi_missile", DefCatalog.MechRulesId,
        };
        foreach (var id in ids) AssertThat(catalog.TryGet<DefBase>(id, out _)).OverrideFailureMessage($"missing {id}").IsTrue();
        AssertThat(catalog.All<LegsDef>().Count()).IsEqual(2);
        AssertThat(catalog.All<BodyDef>().Count()).IsEqual(1);
        AssertThat(catalog.All<WeaponDef>().Count()).IsEqual(4);
        // Economy (F3.2).
        AssertThat(catalog.TryGet<DefBase>(DefCatalog.EconomyRulesId, out _)).IsTrue();
        AssertThat(catalog.EconomyRules.StartingPoints).IsEqual(500);
        AssertThat(catalog.EconomyRules.SellRefundFraction).IsEqual(0.5f);
        AssertThat(catalog.EconomyRules.PrepSellRefundFraction).IsEqual(0.75f);
        // Emplacements (F3.4): three tiers each; Skitters go for blockers, not turrets.
        var table = catalog.BuildEmplacementTable();
        AssertThat(table.Count).IsEqual(2);
        var ac = table[table.IndexOf("emplacement.autocannon")];
        AssertThat(ac.TierCount).IsEqual(3);
        AssertThat(ac.Cost).IsEqual(300);
        AssertThat(ac.Tiers![1].UpgradeCost).IsEqual(200);
        AssertThat(ac.Tiers![2].Range).IsEqual(50f);
        var bar = table[table.IndexOf("emplacement.barricade")];
        AssertThat(bar.Kind).IsEqual(Bulwark.Sim.Td.EmplacementKind.Barricade);
        AssertThat(bar.Tiers![2].Hp).IsEqual(8000f);
        var prio = catalog.Get<EnemyDef>("enemy.skitter").ToStats().TargetPriority!;
        // F3.5: blockers are attacked when they're on the route (AttackBlocker), not through aggro priorities.
        AssertThat(prio).IsEqual(new[] { Bulwark.Sim.Combat.TargetKind.Player, Bulwark.Sim.Combat.TargetKind.Squad, Bulwark.Sim.Combat.TargetKind.Fob });
        AssertThat(ac.BreachCost).IsEqual(400f);
        AssertThat(bar.BreachCost).IsEqual(40f);
        AssertThat(catalog.Get<EnemyDef>("enemy.skitter").KillPoints).IsEqual(5);
        AssertThat(catalog.Get<EnemyDef>("enemy.spitter").KillPoints).IsEqual(10);
    }

    [TestCase]
    public void DefaultLoadoutMatchesTheTunedFeel()
    {
        var a = Load().Assemble(MechLoadout.Default);
        AssertThat(a.CanLaunch).IsTrue();
        AssertThat(a.LoadWeight).IsEqual(3600f);
        AssertThat(a.WeightFactor).IsEqualApprox(0.70f, 1e-5f);
        AssertThat(a.Movement.MaxSpeed).IsEqualApprox(9.1f, 1e-3f);
        AssertThat(a.Movement.BoostSpeed).IsEqualApprox(16.1f, 1e-3f);
        AssertThat(MechMovementStats.Deg(150.5f)).IsEqualApprox(a.Movement.TurnRate, 1e-4f);
        AssertThat(a.Energy.Capacity).IsEqual(1000f);
        AssertThat(a.Energy.RedlineRecoverFraction).IsEqual(0.3f);
    }

    [TestCase]
    public void TankLoadoutLaunchesButCannotJumpOrAirBoost()
    {
        var a = Load().Assemble(MechLoadout.Default with { LegsId = "legs.tank_bastion" });
        AssertThat(a.CanLaunch).IsTrue();
        AssertThat(a.Legs.Type).IsEqual(LegType.Tank);
        AssertThat(a.Movement.JumpVelocity).IsEqual(0f);
        AssertThat(a.Movement.LiftAcceleration).IsEqual(0f);
        AssertThat(a.Legs.BraceFree).IsTrue();
        AssertThat(a.Derived.Stability).IsGreater(Load().Assemble(MechLoadout.Default).Derived.Stability);
    }

    [TestCase]
    public void RifleFitsEitherArmButNotTheShoulder()
    {
        var catalog = Load();
        AssertThat(catalog.Assemble(MechLoadout.Default with { LeftArmId = "weapon.assault_rifle" }).CanLaunch).IsTrue();
        var bad = catalog.Assemble(MechLoadout.Default with { ShoulderId = "weapon.assault_rifle", RightArmId = "weapon.multi_missile" });
        AssertThat(bad.CanLaunch).IsFalse();
        AssertThat(bad.Problems.Count).IsEqual(2);
    }

    [TestCase]
    public void NewWeaponsAndSandboxLoadout()
    {
        var catalog = Load();
        var laser = catalog.Get<WeaponDef>("weapon.laser_rifle").ToStats();
        AssertThat(laser.IsEnergyWeapon).IsTrue();
        AssertThat(laser.MagazineSize).IsEqual(0);
        AssertThat(laser.DamageType).IsEqual(DamageType.Energy);
        var mg = catalog.Get<WeaponDef>("weapon.machine_gun").ToStats();
        AssertThat(mg.RoundsPerMinute).IsEqual(1200f);
        AssertThat(mg.Spread).IsGreater(0f);
        var missile = catalog.Get<WeaponDef>("weapon.multi_missile").ToStats();
        AssertThat(missile.HomingTurnRate).IsGreater(0f);
        AssertThat(missile.SalvoInterval).IsGreater(0f);

        var sandbox = catalog.Assemble(MechLoadout.Default with { LeftArmId = "weapon.machine_gun" });
        AssertThat(sandbox.CanLaunch).IsTrue();
        AssertThat(sandbox.LoadRatio).IsEqualApprox(4250f / 6000f, 1e-4f);
        AssertThat(sandbox.Movement.MaxSpeed).IsEqualApprox(13f * (1f - 0.5f * 4250f / 6000f), 1e-3f);
    }

    [TestCase]
    public void SkitterDefLoadsIntoTheEnemyTypeTable()
    {
        var table = Load().BuildEnemyTypeTable();
        AssertThat(table.Count).IsGreaterEqual(1);
        var skitter = table[table.TypeIdOf("enemy.skitter")];
        AssertThat(skitter.MaxSpeed).IsEqual(7f);
        AssertThat(skitter.SizeClass).IsEqual(Bulwark.Sim.Swarm.EnemySizeClass.Small);
        AssertThat(skitter.MaxHp).IsGreater(0f);
    }

    [TestCase]
    public void UnknownIdsGiveClearErrors()
    {
        AssertThrown(() => Load().Assemble(MechLoadout.Default with { BodyId = "body.nope" }))
            .IsInstanceOf<KeyNotFoundException>()
            .HasMessage("No BodyDef with ID 'body.nope'.");
    }

    [TestCase]
    public void InvalidAndDuplicateDefsAreRejected()
    {
        var catalog = new DefCatalog();
        AssertThat(catalog.Add(new BodyDef { Id = "legs.wrong_prefix", DisplayName = "x" })).IsFalse();
        var good = new WeaponDef
        {
            Id = "weapon.t", DisplayName = "T", Slots = (int)WeaponSlots.Arms, Weight = 1, Damage = 1,
            RoundsPerMinute = 1, MagazineSize = 1, ProjectileSpeed = 1,
        };
        AssertThat(catalog.Add(good)).IsTrue();
        AssertThat(catalog.Add(good)).IsFalse();
        AssertThat(catalog.Errors.Count).IsEqual(2);
    }
}
