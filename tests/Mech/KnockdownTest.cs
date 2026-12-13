namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.8 in-engine: missile splash knocks the mech down into a Jolt tumble; it gets up after resting,
/// is immune for a while, can stand up early for energy; the tank shrugs off one missile; light hits never count.</summary>
[TestSuite]
[RequireGodotRuntime]
public class KnockdownTest
{
    private static (Node Root, MechController Mech) Setup(ISceneRunner runner)
    {
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        Bootstrap.Services.Get<EnemySim>().Clear();
        return (root, mech);
    }

    /// <summary>Drops missiles straight onto the ground at <paramref name="point"/> (x, z); they burst on impact.</summary>
    private static void Missiles(MechController owner, Vector3 point, int count)
    {
        var hf = HeightField();
        var pool = Bootstrap.Services.Get<PlayerProjectiles>().Pool;
        for (int i = 0; i < count; i++)
            pool.Spawn(new ProjectileSpawn
            {
                Position = new Vector3(point.X, hf.Sample(point.X, point.Z) + 4f + i * 0.5f, point.Z),
                Velocity = Vector3.Down * 120f, Lifetime = 2f, Damage = 300f, OwnerId = owner.PeerId, Impulse = 8f,
                SplashRadius = 4f, VisualId = 1,
            });
    }

    private static float Tilt(MechController mech) =>
        Mathf.RadToDeg(mech.GetNode<Node3D>("Visual").Transform.Basis.Y.Normalized().AngleTo(Vector3.Up));

    [TestCase(Timeout = 120000)]
    public async Task SalvoKnocksTheBipedDownThenItGetsUpAndIsImmune()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Setup(runner);
        var events = Bootstrap.Services.Get<EventBus>();
        int downs = 0, ups = 0;
        EventCallback<MechKnockedDown> onDown = (in MechKnockedDown _) => downs++;
        EventCallback<MechGotUp> onUp = (in MechGotUp _) => ups++;
        events.Subscribe(onDown);
        events.Subscribe(onUp);
        try
        {
            await PhysicsFrames(root, 10);
            float yaw = mech.BodyYaw;
            var start = mech.GlobalPosition;
            float ap0 = mech.GetAP();
            // Two missiles 1.5 m outside the body on +X: 2 × 8 × 0.72 × 12 ≈ 138 > Stability 100.
            Missiles(mech, start + new Vector3(3.1f, 0, 0), 2);
            await PhysicsFrames(root, 10);
            AssertThat(downs).IsEqual(1);
            AssertThat(mech.IsKnockedDown()).IsTrue();
            AssertThat(mech.TumbleBody).IsNotNull();
            AssertThat(mech.GetAP()).IsLess(ap0); // self-splash at 25%
            AssertThat(mech.GetNode<CollisionShape3D>("Shape").Disabled).IsTrue();

            // Tumbling: flung away from the blast, topples, can't fire.
            long shots = mech.ShotsFired;
            float maxTilt = 0f, minX = 0f;
            for (int i = 0; i < 90; i++)
            {
                SendInput(0f, 1f, yaw, fireRight: true);
                await PhysicsFrames(root, 1);
                maxTilt = MathF.Max(maxTilt, Tilt(mech));
                minX = MathF.Min(minX, mech.GlobalPosition.X - start.X);
            }
            AssertThat(maxTilt).OverrideFailureMessage($"max tilt {maxTilt:0}°").IsGreater(45f);
            AssertThat(minX).OverrideFailureMessage($"pushed {minX:0.00} m").IsLess(-1f);
            AssertThat(mech.ShotsFired).IsEqual(shots);
            SendInput(0f, 0f, yaw);

            // Gets up on its own after resting.
            for (int i = 0; i < 6 * 60 && ups == 0; i++) await PhysicsFrames(root, 1);
            AssertThat(ups).IsEqual(1);
            AssertThat(mech.IsKnockedDown()).IsFalse();
            AssertThat(mech.TumbleBody).IsNull();
            await PhysicsFrames(root, 2);
            AssertThat(mech.GetNode<CollisionShape3D>("Shape").Disabled).IsFalse();
            AssertThat(Tilt(mech)).IsLess(1f);
            var flow = Bootstrap.Services.Get<FlowFieldService>().Current!;
            AssertThat(flow.IsSolidAt(mech.GlobalPosition.X, mech.GlobalPosition.Z)).IsFalse();
            AssertThat(mech.GetKnockdownImmunity()).IsGreater(1f);
            var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
            AssertThat(hud["stable_tag"].AsBool()).IsTrue();

            // Immune: the same salvo does nothing to the gauge.
            var here = mech.GlobalPosition;
            Missiles(mech, here + new Vector3(3.1f, 0, 0), 2);
            await PhysicsFrames(root, 20);
            AssertThat(downs).IsEqual(1);
            AssertThat(mech.GetStabilityFraction()).IsEqual(0f);

            // After the immunity it can go down again.
            await PhysicsFrames(root, 100);
            AssertThat(mech.GetKnockdownImmunity()).IsEqual(0f);
            here = mech.GlobalPosition;
            Missiles(mech, here + new Vector3(3.1f, 0, 0), 2);
            await PhysicsFrames(root, 15);
            AssertThat(downs).IsEqual(2);
        }
        finally
        {
            events.Unsubscribe(onDown);
            events.Unsubscribe(onUp);
        }
    }

    [TestCase(Timeout = 120000)]
    public async Task EarlyGetUpNeedsRestAndCostsEnergy()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Setup(runner);
        await PhysicsFrames(root, 10);
        float yaw = mech.BodyYaw;
        Missiles(mech, mech.GlobalPosition + new Vector3(3.1f, 0, 0), 2);
        await PhysicsFrames(root, 10);
        AssertThat(mech.IsKnockedDown()).IsTrue();

        // Wait until it rests; jump before 0.8 s at rest is ignored.
        for (int i = 0; i < 300 && mech.Knockdown.Phase != KnockdownPhase.Resting; i++) await PhysicsFrames(root, 1);
        AssertThat(mech.Knockdown.Phase).IsEqual(KnockdownPhase.Resting);
        SendInput(0f, 0f, yaw, jump: true);
        await PhysicsFrames(root, 4);
        SendInput(0f, 0f, yaw);
        AssertThat(mech.Knockdown.Phase).IsEqual(KnockdownPhase.Resting);

        for (int i = 0; i < 120 && !mech.CanGetUpEarly(); i++) await PhysicsFrames(root, 1);
        AssertThat(mech.CanGetUpEarly()).IsTrue();
        var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
        AssertThat(((string[])hud["warnings"].AsStringArray())).Contains("KNOCKED DOWN", "GET UP: SPACE");
        float energy = mech.GetEnergy();
        float restTime = mech.Knockdown.PhaseTime;
        SendInput(0f, 0f, yaw, jump: true);
        await PhysicsFrames(root, 4);
        SendInput(0f, 0f, yaw);
        AssertThat(mech.Knockdown.Phase).IsEqual(KnockdownPhase.GettingUp);
        AssertThat(restTime).IsLess(1.4f); // well before the automatic 1.5 s
        AssertThat(energy - mech.GetEnergy()).IsBetween(240f, 260f);
        await PhysicsFrames(root, 45);
        AssertThat(mech.IsKnockedDown()).IsFalse();
    }

    [TestCase(Timeout = 120000)]
    public async Task TankShrugsOffOneMissileAndLightHitsNeverCount()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, biped) = Setup(runner);
        var tank = GD.Load<PackedScene>("res://scenes/mech/mech.tscn").Instantiate<MechController>();
        tank.Name = "Tank";
        tank.PeerId = 2;
        tank.LegsId = "legs.tank_bastion";
        root.AddChild(tank);
        var hf = HeightField();
        var bp = biped.GlobalPosition;
        await PlaceOnTerrain(tank, hf, bp.X + 30f, bp.Z, 0f);
        AssertThat(tank.Stability).IsEqual(320f);

        // A missile right on the tank (inside its body): 96 > its 80 minimum, but far below 320.
        Missiles(tank, tank.GlobalPosition, 1);
        await PhysicsFrames(root, 10);
        AssertThat(tank.IsKnockedDown()).IsFalse();
        AssertThat(tank.GetStabilityFraction()).IsBetween(0.05f, 0.3f); // 96/320 = 0.3, already draining at 320/s
        // One at 1 m outside its body: 78 < 80, doesn't even count.
        await PhysicsFrames(root, 90);
        AssertThat(tank.GetStabilityFraction()).IsEqual(0f);
        Missiles(tank, tank.GlobalPosition + new Vector3(2.6f, 0, 0), 1);
        await PhysicsFrames(root, 10);
        AssertThat(tank.GetStabilityFraction()).IsEqual(0f);

        // Light hits on the biped: a glob's impulse is under the minimum, bites carry none.
        var catalog = Bootstrap.Services.Get<DefCatalog>();
        var spitter = catalog.Get<EnemyDef>("enemy.spitter");
        float glob = spitter.ProjectileImpulse * catalog.CombatRules.MechImpulseScale;
        AssertThat(glob).IsLess(biped.GetMinHitFraction() * biped.Stability);
        for (int i = 0; i < 40; i++)
        {
            biped.ApplyDamage(new DamageResult(10f, spitter.ProjectileImpulse), biped.GlobalPosition, Vector3.Right, 0);
            biped.ApplyDamage(new DamageResult(10f, catalog.Get<EnemyDef>("enemy.skitter").MeleeImpulse), biped.GlobalPosition, Vector3.Right, 0);
        }
        await PhysicsFrames(root, 2);
        AssertThat(biped.IsKnockedDown()).IsFalse();
        AssertThat(biped.GetStabilityFraction()).IsEqual(0f);
    }
}
