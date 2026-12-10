namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using System.Linq;
using Bulwark.Mech;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Targets;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F1.7: magazines and reload, MG rate and spread, energy weapons, missile salvos (pure).</summary>
[TestSuite]
public class WeaponMechanicsTest
{
    private const float Dt = 1f / 30f;

    private static readonly WeaponStats Rifle = new()
    {
        Id = "weapon.t_rifle", Slots = WeaponSlots.Arms, RoundsPerMinute = 600f, ProjectileSpeed = 400f, Range = 450f,
        Damage = 120f, MagazineSize = 40, ReloadSeconds = 2f,
    };

    private static readonly WeaponStats MachineGun = Rifle with
    {
        Id = "weapon.t_mg", RoundsPerMinute = 1200f, MagazineSize = 150, ReloadSeconds = 3.5f, Spread = MechMovementStats.Deg(2.5f),
    };

    private static readonly WeaponStats Laser = Rifle with
    {
        Id = "weapon.t_laser", DamageType = DamageType.Energy, RoundsPerMinute = 120f, MagazineSize = 0, ReloadSeconds = 0f,
        EnergyPerShot = 120f, ProjectileSpeed = 900f, VisualId = 2,
    };

    private static readonly WeaponStats Missile = new()
    {
        Id = "weapon.t_missile", Slots = WeaponSlots.Shoulder, RoundsPerMinute = 300f, ProjectileSpeed = 120f, Range = 600f,
        Damage = 300f, MagazineSize = 6, ReloadSeconds = 4f, LockOn = true, MaxLocks = 6, LockTimePerLock = 0.3f,
        HomingTurnRate = 4f, LaunchSpread = MechMovementStats.Deg(12f), SalvoInterval = 0.08f, VisualId = 1,
    };

#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
    private static WeaponFireInput Input(bool right = false, bool left = false, bool shoulder = false, bool reload = false) => new()
    {
        FireRight = right,
        FireLeft = left,
        FireShoulder = shoulder,
        Reload = reload,
        AimPoint = new Vector3(0, 0, -100),
        AimForward = Vector3.Forward,
        RightMuzzle = new Vector3(1, 0, 0),
        LeftMuzzle = new Vector3(-1, 0, 0),
        ShoulderMuzzle = new Vector3(0.9f, 1, 0),
    };

    private sealed class Rig
    {
        public readonly ProjectilePool Pool = new(2048);
        public MechEnergy Energy = MechEnergy.Full(MechEnergyStats.Default);
        public readonly MechWeapons Weapons;
        public MechFcs? Fcs;

        public Rig(WeaponStats? right = null, WeaponStats? left = null, WeaponStats? shoulder = null, uint seed = 7) =>
            Weapons = new MechWeapons(right, left, shoulder, seed);

        public int Tick(WeaponFireInput input) => Weapons.Step(input, Dt, Pool, 1, ref Energy, MechEnergyStats.Default, Fcs);

        public int Ticks(int n, WeaponFireInput input)
        {
            int shots = 0;
            for (int i = 0; i < n; i++)
            {
                shots += Tick(input);
                Energy.Update(Dt, MechEnergyStats.Default);
            }
            return shots;
        }
    }

    [TestCase]
    public void MagazineEmptiesThenReloadsThenFiresAgain()
    {
        var rig = new Rig(Rifle);
        int shots = rig.Ticks(150, Input(right: true)); // 5 s held
        // 40 rounds in 3.9 s, then a 2 s reload; firing resumes at ~5.9 s (outside the window).
        AssertThat(shots).IsEqual(40);
        AssertThat(rig.Weapons.Ammo(WeaponSlot.RightArm)).IsEqual(0);
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.RightArm)).IsTrue();

        rig.Ticks(30, Input());
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.RightArm)).IsFalse();
        AssertThat(rig.Weapons.Ammo(WeaponSlot.RightArm)).IsEqual(40);
        AssertThat(rig.Tick(Input(right: true))).IsEqual(1);
        AssertThat(rig.Weapons.Ammo(WeaponSlot.RightArm)).IsEqual(39);
    }

    [TestCase]
    public void NoShotsDuringReloadAndProgressIsReported()
    {
        var rig = new Rig(Rifle);
        rig.Ticks(120, Input(right: true)); // empties at ~3.9 s; reloading
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.RightArm)).IsTrue();
        float p0 = rig.Weapons.ReloadProgress(WeaponSlot.RightArm);
        int during = rig.Ticks(30, Input(right: true));
        AssertThat(during).IsEqual(0);
        AssertThat(rig.Weapons.ReloadProgress(WeaponSlot.RightArm)).IsGreater(p0);
    }

    [TestCase]
    public void ManualReloadRefillsAPartialMagazineAndIgnoresAFullOne()
    {
        var rig = new Rig(Rifle);
        rig.Tick(Input(reload: true));
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.RightArm)).IsFalse(); // full: nothing to do

        rig.Ticks(15, Input(right: true)); // 5 rounds
        AssertThat(rig.Weapons.Ammo(WeaponSlot.RightArm)).IsEqual(35);
        rig.Tick(Input(reload: true));
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.RightArm)).IsTrue();
        rig.Ticks(61, Input());
        AssertThat(rig.Weapons.Ammo(WeaponSlot.RightArm)).IsEqual(40);
    }

    [TestCase]
    public void MachineGunFiresTwentyPerSecondWithinItsSpreadCone()
    {
        var rig = new Rig(left: MachineGun);
        int shots = rig.Ticks(30, Input(left: true));
        AssertThat(shots).IsEqual(20);

        var baseDir = (new Vector3(0, 0, -100) - new Vector3(-1, 0, 0)).Normalized();
        float maxAngle = 0f;
        for (int i = 0; i < rig.Pool.Count; i++)
        {
            var d = rig.Pool.Velocity[rig.Pool.ActiveSlot(i)].Normalized();
            maxAngle = MathF.Max(maxAngle, MathF.Acos(Math.Clamp(d.Dot(baseDir), -1f, 1f)));
        }
        AssertThat(maxAngle).IsLessEqual(MachineGun.Spread + 1e-4f);
        AssertThat(maxAngle).IsGreater(MachineGun.Spread * 0.3f); // it really does spread
    }

    [TestCase]
    public void SpreadIsDeterministicForTheSameSeed()
    {
        static List<Vector3> Fire(uint seed)
        {
            var rig = new Rig(left: MachineGun, seed: seed);
            rig.Ticks(15, Input(left: true));
            return Enumerable.Range(0, rig.Pool.Count).Select(i => rig.Pool.Velocity[rig.Pool.ActiveSlot(i)]).ToList();
        }
        var a = Fire(42);
        var b = Fire(42);
        var c = Fire(43);
        AssertThat(a.SequenceEqual(b)).IsTrue();
        AssertThat(a.SequenceEqual(c)).IsFalse();
    }

    [TestCase]
    public void LaserDrainsEnergyStopsAtRedlineAndRecovers()
    {
        var rig = new Rig(Laser);
        AssertThat(rig.Weapons.MagazineSize(WeaponSlot.RightArm)).IsEqual(0);
        int first = rig.Tick(Input(right: true));
        AssertThat(first).IsEqual(1);
        AssertThat(rig.Energy.Current).IsEqual(1000f - 120f);

        // Hold until redline. Shots are 0.5 s apart and regen resumes 0.4 s after each, so every gap recovers
        // ~40 energy: net ~80 per shot after the first → about 11 shots from full, more than 1000/120.
        int shots = 1, ticks = 0;
        while (!rig.Energy.Redlined && ticks++ < 600) shots += rig.Ticks(1, Input(right: true));
        AssertThat(rig.Energy.Redlined).IsTrue();
        AssertThat(shots).IsBetween(10, 12);

        int whileRedlined = rig.Ticks(20, Input(right: true));
        AssertThat(whileRedlined).IsEqual(0);

        while (rig.Energy.Redlined) rig.Ticks(1, Input());
        AssertThat(rig.Tick(Input(right: true))).IsEqual(1);
    }

    /// <summary>Two dummies in front, an FCS stepped until it holds <paramref name="locks"/> locks.</summary>
    private static (Rig Rig, int A, int B) WithLocks(int locks, int bodyMaxLocks = 4)
    {
        var dummies = new DummyTargets();
        int a = dummies.Add(new Vector3(-5, 0, -80));
        int b = dummies.Add(new Vector3(6, 0, -90));
        var registry = new TargetRegistry();
        registry.Add(dummies);
        var rig = new Rig(shoulder: Missile) { Fcs = new MechFcs(0.35f, 250f, bodyMaxLocks, Missile) };
        var fcsInput = new FcsInput { Head = Vector3.Zero, AimYaw = 0f, AimPitch = 0f };
        for (int i = 0; i < 200 && rig.Fcs.TotalLocks < locks; i++) rig.Fcs.Step(fcsInput, registry, null, Dt);
        return (rig, DummyTargets.IdOf(a), DummyTargets.IdOf(b));
    }

    [TestCase]
    public void SalvoLaunchesOneHomingMissilePerLockAndClearsLocks()
    {
        var (rig, a, b) = WithLocks(4);
        AssertThat(rig.Fcs!.TotalLocks).IsEqual(4);

        rig.Tick(Input(shoulder: true));
        rig.Ticks(15, Input());
        AssertThat(rig.Pool.Count).IsEqual(4);
        AssertThat(rig.Fcs.TotalLocks).IsEqual(0);
        AssertThat(rig.Weapons.Ammo(WeaponSlot.Shoulder)).IsEqual(2);

        var targets = Enumerable.Range(0, 4).Select(i => rig.Pool.HomingTargetId[rig.Pool.ActiveSlot(i)]).ToList();
        AssertThat(targets.Count(t => t == a)).IsEqual(2);
        AssertThat(targets.Count(t => t == b)).IsEqual(2);

        // Staggered by the salvo interval: launch times differ by 0.08 s.
        var launchTimes = new List<float>();
        var (rig2, _, _) = WithLocks(4);
        for (int k = 0; k < 15; k++)
        {
            int before = rig2.Pool.Count;
            rig2.Tick(Input(shoulder: k == 0));
            for (int i = before; i < rig2.Pool.Count; i++)
                launchTimes.Add(k * Dt + (Dt - rig2.Pool.FirstStep[rig2.Pool.ActiveSlot(i)]));
        }
        for (int i = 1; i < launchTimes.Count; i++)
            AssertThat(launchTimes[i] - launchTimes[i - 1]).IsEqualApprox(0.08f, 1e-4f);

        // Fanned out at launch, and homing parameters set.
        int s0 = rig.Pool.ActiveSlot(0);
        AssertThat(rig.Pool.TurnRate[s0]).IsEqual(4f);
        AssertThat(rig.Pool.ProximityRadius[s0]).IsEqual(MechWeapons.MissileProximity);
        AssertThat(rig.Pool.VisualId[s0]).IsEqual((byte)1);
    }

    [TestCase]
    public void NoLocksDumbFiresOneUnguidedMissile()
    {
        var rig = new Rig(shoulder: Missile);
        rig.Tick(Input(shoulder: true));
        rig.Ticks(10, Input());
        AssertThat(rig.Pool.Count).IsEqual(1);
        int s = rig.Pool.ActiveSlot(0);
        AssertThat(rig.Pool.HomingTargetId[s]).IsEqual(0);
        var expected = (new Vector3(0, 0, -100) - new Vector3(0.9f, 1, 0)).Normalized();
        AssertThat(rig.Pool.Velocity[s].Normalized().DistanceTo(expected)).IsLess(1e-4f);
        AssertThat(rig.Weapons.Ammo(WeaponSlot.Shoulder)).IsEqual(5);
    }

    [TestCase]
    public void SalvoIsLimitedByAmmoAndEmptyMagazineReloads()
    {
        var (rig, _, _) = WithLocks(6, bodyMaxLocks: 6);
        rig.Tick(Input(shoulder: true));
        rig.Ticks(20, Input());
        AssertThat(rig.Pool.Count).IsEqual(6);
        AssertThat(rig.Weapons.Ammo(WeaponSlot.Shoulder)).IsEqual(0);
        AssertThat(rig.Weapons.IsReloading(WeaponSlot.Shoulder)).IsTrue();

        rig.Tick(Input(shoulder: true)); // reloading: ignored
        AssertThat(rig.Pool.Count).IsEqual(6);
        rig.Ticks(121, Input());
        AssertThat(rig.Weapons.Ammo(WeaponSlot.Shoulder)).IsEqual(6);
    }
#pragma warning restore GdUnit0501
}
