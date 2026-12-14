namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Targets;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F1.7 in-engine, through commands: MG rate + reload, a missile salvo homing onto a dummy, the laser on energy.</summary>
[TestSuite]
[RequireGodotRuntime]
public class WeaponsPassTest
{
    private static async Task<(Node Root, MechController Mech)> Setup(string? rightArmOverride = null)
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        if (rightArmOverride is not null)
        {
            var pos = mech.GlobalPosition;
            mech.Free();
            mech = GD.Load<PackedScene>("res://scenes/mech/mech.tscn").Instantiate<MechController>();
            mech.RightArmId = rightArmOverride;
            mech.Name = "Mech";
            root.AddChild(mech);
            mech.GlobalPosition = pos;
        }
        await PhysicsFrames(root, 5);
        return (root, mech);
    }

    private static Vector3 Head(MechController mech) =>
        mech.GlobalPosition + Basis.FromEuler(new Vector3(0, mech.BodyYaw, 0)) * mech.Assembly!.Body.HeadCameraOffset;

    private static void Aim(MechController mech, Vector3 point, bool fireLeft = false, bool fireRight = false,
        bool fireShoulder = false, bool reload = false, bool boost = false, float moveForward = 0f)
    {
        var d = point - Head(mech);
        SendInput(0f, moveForward, MathF.Atan2(-d.X, -d.Z), MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()),
            boost: boost, fireRight: fireRight, aimPoint: point, fireLeft: fireLeft, fireShoulder: fireShoulder, reload: reload);
    }

    [TestCase]
    public async Task MachineGunFiresTwentyPerSecondAndReloads()
    {
        var (root, mech) = await Setup();
        AssertThat(mech.GetWeaponId(1)).IsEqual("weapon.machine_gun");
        var ahead = Head(mech) + new Vector3(30, -3, -40); // away from the dummies: no soft-lock
        long before = mech.ShotsFired;
        Aim(mech, ahead, fireLeft: true);
        await PhysicsFrames(root, 60); // 1 s
        Aim(mech, ahead);
        await PhysicsFrames(root, 2);
        long fired = mech.ShotsFired - before;
        // ~62 physics frames ≈ 1.03 s, and the 30 Hz sim clock isn't phase-locked to physics frames: 20 ± 2.
        AssertThat(fired).IsBetween(18L, 22L);
        AssertThat(mech.GetAmmo(1)).IsEqual(150 - (int)fired);

        Aim(mech, ahead, reload: true);
        // Applied on the next 30 Hz sim tick; under load two physics frames can pass without one.
        for (int i = 0; i < 10 && !mech.IsReloading(1); i++) await PhysicsFrames(root, 1);
        Aim(mech, ahead);
        AssertThat(mech.IsReloading(1)).IsTrue();
        await PhysicsFrames(root, (int)(3.6f * Engine.PhysicsTicksPerSecond));
        AssertThat(mech.IsReloading(1)).IsFalse();
        AssertThat(mech.GetAmmo(1)).IsEqual(150);
    }

    [TestCase]
    public async Task MissileSalvoHomesOntoTheLockedDummy()
    {
        var (root, mech) = await Setup();
        var dummies = Bootstrap.Services.Get<DummyTargets>();
        var target = dummies.Position[0]; // static dummy
        Aim(mech, target);
        int frames = 0;
        while (mech.GetLockCount() < 4 && frames++ < 240) await PhysicsFrames(root, 1);
        AssertThat(mech.GetLockCount()).IsEqual(4);

        var impacts = new List<ProjectileImpact>();
        var events = Bootstrap.Services.Get<EventBus>();
        EventCallback<ProjectileImpact> onImpact = (in ProjectileImpact e) => impacts.Add(e);
        events.Subscribe(onImpact);
        try
        {
            Aim(mech, target, fireShoulder: true);
            // The salvo fires on the next sim tick (30 Hz); under load two physics frames can pass without one.
            for (int i = 0; i < 10 && mech.GetLockCount() > 0; i++) await PhysicsFrames(root, 1);
            Aim(mech, target);
            AssertThat(mech.GetLockCount()).IsEqual(0); // consumed by the salvo
            int waited = 0;
            while (impacts.Count < 4 && waited++ < 240) await PhysicsFrames(root, 1);

            AssertThat(impacts.Count).IsEqual(4);
            foreach (var hit in impacts)
            {
                AssertThat(hit.Surface).IsEqual(ImpactSurface.Target);
                AssertThat(hit.Position.DistanceTo(dummies.Position[0])).IsLess(3f);
            }
            AssertThat(mech.GetAmmo(2)).IsEqual(2);
        }
        finally
        {
            events.Unsubscribe(onImpact);
        }
    }

    [TestCase]
    public async Task LaserDrawsEnergyAndStopsAtRedline()
    {
        var (root, mech) = await Setup(rightArmOverride: "weapon.laser_rifle");
        AssertThat(mech.IsEnergyWeapon(0)).IsTrue();
        var ahead = Head(mech) + new Vector3(30, -3, -40);
        float start = mech.GetEnergy();
        Aim(mech, ahead, fireRight: true);
        int waitFrames = 0;
        while (mech.ShotsFired == 0 && waitFrames++ < 20) await PhysicsFrames(root, 1); // first sim tick after the command
        AssertThat(mech.ShotsFired).IsEqual(1L);
        AssertThat(mech.GetEnergy()).IsLessEqual(start - 120f + 1f);

        // Boost as well so energy runs out quickly; the laser must stop firing once redlined.
        Aim(mech, ahead, fireRight: true, boost: true, moveForward: 1f);
        int frames = 0;
        while (!mech.IsRedlined() && frames++ < 400) await PhysicsFrames(root, 1);
        AssertThat(mech.IsRedlined()).IsTrue();
        long atRedline = mech.ShotsFired;
        await PhysicsFrames(root, 20);
        AssertThat(mech.IsRedlined()).IsTrue();
        AssertThat(mech.ShotsFired).IsEqual(atRedline);
        Aim(mech, ahead);
    }
}
