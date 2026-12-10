namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Targets;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>
/// F1.6 AC (in-engine, through commands): a static and a moving dummy can be soft-locked; the missile
/// gets N locks over time. Sandbox training range: dummy 0 static at (−12, 25), dummy 1 ping-pongs ±12 m
/// along X around (0, 15). The mech spawns at (0, 60) facing north.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class LockOnTest
{
    private sealed record Scene(Node Root, MechController Mech, TrainingRange Range, DummyTargets Dummies);

    private static async Task<Scene> Setup()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 5);
        return new Scene(root, mech, root.GetNode<TrainingRange>("TrainingRange"), Bootstrap.Services.Get<DummyTargets>());
    }

    private static Vector3 Head(MechController mech) =>
        mech.GlobalPosition + Basis.FromEuler(new Vector3(0, mech.BodyYaw, 0)) * mech.Assembly!.Body.HeadCameraOffset;

    /// <summary>Aims (through a command) from the head at a world point; optionally fires the rifle.</summary>
    private static void AimAt(MechController mech, Vector3 point, bool fire = false)
    {
        var d = point - Head(mech);
        float yaw = MathF.Atan2(-d.X, -d.Z);
        float pitch = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length());
        SendInput(0f, 0f, yaw, pitch, fireRight: fire, aimPoint: point);
    }

    private static int DummyIndex(Scene s, int viewIndex) => s.Range.TargetIdOf(viewIndex) - DummyTargets.IdBase;

    [TestCase]
    public async Task StaticDummyIsSoftLockedAndRoundsConvergeOnIt()
    {
        var s = await Setup();
        int i = DummyIndex(s, 0);
        var target = s.Dummies.Position[i];
        AimAt(s.Mech, target, fire: true);
        await PhysicsFrames(s.Root, 20);

        AssertThat(s.Mech.GetPrimaryTargetId()).IsEqual(s.Range.TargetIdOf(0));
        var pool = Bootstrap.Services.Get<PlayerProjectiles>().Pool;
        AssertThat(pool.Count).IsGreater(0);
        for (int k = 0; k < pool.Count; k++)
        {
            int slot = pool.ActiveSlot(k);
            // The round's flight line passes through the dummy (rounds pass through: dummies aren't hittable until F2.5).
            var dir = pool.Velocity[slot].Normalized();
            var rel = target - pool.Position[slot];
            float missDistance = (rel - dir * rel.Dot(dir)).Length();
            AssertThat(missDistance).IsLess(0.3f);
        }
        AimAt(s.Mech, target);
    }

    [TestCase]
    public async Task MovingDummyIsSoftLockedAndLed()
    {
        var s = await Setup();
        int i = DummyIndex(s, 1);
        var pathCentre = s.Dummies.Position[i] with { X = 0f };
        AimAt(s.Mech, pathCentre, fire: true);

        var pool = Bootstrap.Services.Get<PlayerProjectiles>().Pool;
        float lifetime = 450f / 400f; // rifle range / speed
        int ledShots = 0, lockedFrames = 0;
        for (int f = 0; f < 60; f++)
        {
            await PhysicsFrames(s.Root, 1);
            if (s.Mech.GetPrimaryTargetId() == s.Range.TargetIdOf(1)) lockedFrames++;
            var dummyPos = s.Dummies.Position[i];
            var dummyVel = s.Dummies.Velocity[i];
            for (int k = 0; k < pool.Count; k++)
            {
                int slot = pool.ActiveSlot(k);
                if (pool.TimeLeft[slot] < lifetime - 2f / 30f) continue; // only rounds fired this tick
                var dir = pool.Velocity[slot].Normalized();
                var direct = (dummyPos - pool.Position[slot]).Normalized();
                // Leading: the shot is angled ahead of the dummy, toward where it is moving.
                if ((dir - direct).Dot(dummyVel) > 0f) ledShots++;
            }
        }
        AimAt(s.Mech, pathCentre);

        AssertThat(lockedFrames).IsGreater(50);
        AssertThat(ledShots).IsGreaterEqual(5);
    }

    [TestCase]
    public async Task CycleSwitchesBetweenTwoTargetsInTheBox()
    {
        var s = await Setup();
        var a = s.Dummies.Position[DummyIndex(s, 0)];
        // Aim between the static dummy and the moving dummy's path, then wait until both are in the box.
        var between = a.Lerp(s.Dummies.Position[DummyIndex(s, 1)] with { X = 0f }, 0.5f);
        AimAt(s.Mech, between);
        int frames = 0;
        while (s.Mech.Fcs!.CandidateCount < 2 && frames++ < 300)
            await PhysicsFrames(s.Root, 1);
        AssertThat(s.Mech.Fcs.CandidateCount).IsEqual(2);

        int before = s.Mech.GetPrimaryTargetId();
        AssertThat(before).IsGreaterEqual(DummyTargets.IdBase);
        Bootstrap.Services.Get<Bulwark.Net.Commands.CommandSender>().Send(new Bulwark.Mech.Commands.PlayerInputCommand
        {
            AimYaw = MathF.Atan2(-(between - Head(s.Mech)).X, -(between - Head(s.Mech)).Z),
            AimPitch = MathF.Atan2((between - Head(s.Mech)).Y, new Vector2((between - Head(s.Mech)).X, (between - Head(s.Mech)).Z).Length()),
            AimPoint = between,
            Buttons = Bulwark.Mech.Commands.MechButtons.CycleLock,
        });
        await PhysicsFrames(s.Root, 3);
        int after = s.Mech.GetPrimaryTargetId();
        AssertThat(after).IsNotEqual(before);
        AssertThat(after).IsGreaterEqual(DummyTargets.IdBase);
    }

    [TestCase]
    public async Task MissileGetsFourLocksOverTimeAndDropsThemWhenAimingAway()
    {
        var s = await Setup();
        AssertThat(s.Mech.GetMaxLocks()).IsEqual(4); // min(missile 6, Warden body 4)
        var target = s.Dummies.Position[DummyIndex(s, 0)];
        AimAt(s.Mech, target);

        int frames = 0;
        while (s.Mech.GetLockCount() < 4 && frames < 240)
        {
            await PhysicsFrames(s.Root, 1);
            frames++;
        }
        float seconds = frames / (float)Engine.PhysicsTicksPerSecond;
        AssertThat(s.Mech.GetLockCount()).IsEqual(4);
        AssertThat(seconds).IsBetween(1.1f, 1.6f); // 4 × 0.3 s (+ acquisition and tick rounding)
        await PhysicsFrames(s.Root, 30);
        AssertThat(s.Mech.GetLockCount()).IsEqual(4);
        AssertThat(s.Mech.GetLocksOn(s.Range.TargetIdOf(0))).IsEqual(4); // all locks on the static dummy

        AimAt(s.Mech, Head(s.Mech) + new Vector3(100, 0, 0)); // look 90° away
        await PhysicsFrames(s.Root, 40);
        AssertThat(s.Mech.GetLockCount()).IsEqual(0);
        AssertThat(s.Mech.GetPrimaryTargetId()).IsEqual(-1);
        AssertThat(s.Mech.GetLocksOn(s.Range.TargetIdOf(0))).IsEqual(0);
    }
}
