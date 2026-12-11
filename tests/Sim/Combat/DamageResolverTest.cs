namespace Bulwark.Tests.Sim.Combat;

using Bulwark.Mech;
using Bulwark.Sim.Combat;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F2.5: the single damage pipeline (GDD §3.6, ARCHITECTURE §7).</summary>
[TestSuite]
public class DamageResolverTest
{
    private static readonly CombatRules Rules = CombatRules.Default;

    private static DamageResult Hit(CombatantKind attacker, CombatantKind victim, float kinetic = 0f, float energy = 0f,
        DamageType type = DamageType.Kinetic, float damage = 100f, float impulse = 5f) =>
        DamageResolver.Resolve(new DamageEvent
        {
            Attacker = attacker, Victim = victim, Damage = damage, Type = type, KineticArmour = kinetic, EnergyArmour = energy, Impulse = impulse,
        }, Rules);

    [TestCase]
    public void ArmourCurveByDamageType()
    {
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Enemy).Damage).IsEqual(100f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Enemy, kinetic: 1000f).Damage).IsEqualApprox(50f, 1e-4f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Enemy, kinetic: 400f).Damage).IsEqualApprox(100f * 1000f / 1400f, 1e-3f);
        // Energy hits read the energy rating only.
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Enemy, kinetic: 1000f, energy: 0f, type: DamageType.Energy).Damage).IsEqual(100f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Enemy, kinetic: 0f, energy: 3000f, type: DamageType.Energy).Damage).IsEqualApprox(25f, 1e-4f);
        AssertThat(DamageResolver.ArmourFactor(1e9f, 1000f)).IsGreater(0f); // never immune
    }

    [TestCase]
    public void FriendlyFireTable()
    {
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Player).Damage).IsEqual(25f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.NpcAlly).Damage).IsEqual(25f);
        AssertThat(Hit(CombatantKind.NpcAlly, CombatantKind.Player).Damage).IsEqual(0f);
        AssertThat(Hit(CombatantKind.NpcAlly, CombatantKind.NpcAlly).Damage).IsEqual(0f);
        // Knockback still applies to friendly victims.
        AssertThat(Hit(CombatantKind.NpcAlly, CombatantKind.Player).Impulse).IsEqual(5f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Player).Impulse).IsEqual(5f);
        // Enemies hurt players in full.
        AssertThat(Hit(CombatantKind.Enemy, CombatantKind.Player).Damage).IsEqual(100f);
    }

    [TestCase]
    public void StructuresIgnoreFriendlyFireAndImpulse()
    {
        var friendly = Hit(CombatantKind.Player, CombatantKind.Structure);
        AssertThat(friendly.Damage).IsEqual(0f);
        AssertThat(friendly.Impulse).IsEqual(0f);
        var npc = Hit(CombatantKind.NpcAlly, CombatantKind.Structure);
        AssertThat(npc.Damage).IsEqual(0f);
        var enemy = Hit(CombatantKind.Enemy, CombatantKind.Structure);
        AssertThat(enemy.Damage).IsEqual(100f);
        AssertThat(enemy.Impulse).IsEqual(0f);
        AssertThat(Hit(CombatantKind.Player, CombatantKind.Corpse).Impulse).IsEqual(5f);
    }

    [TestCase]
    public void SplashFallsOffLinearlyToTheEdge()
    {
        AssertThat(DamageResolver.SplashFraction(0f, 4f, Rules)).IsEqual(1f);
        AssertThat(DamageResolver.SplashFraction(2f, 4f, Rules)).IsEqualApprox(0.625f, 1e-5f);
        AssertThat(DamageResolver.SplashFraction(4f, 4f, Rules)).IsEqualApprox(0.25f, 1e-5f);
        AssertThat(DamageResolver.SplashFraction(4.01f, 4f, Rules)).IsEqual(0f);
    }
}
