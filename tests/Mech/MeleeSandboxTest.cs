namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.6 in-engine: Skitters aggro, surround and bite the mech; the crowd blocks walking, boosting
/// pushes through; leashing sends them back to the flow field; HUD/VFX show the damage.</summary>
[TestSuite]
[RequireGodotRuntime]
public class MeleeSandboxTest
{
    [TestCase(Timeout = 120000)]
    public async Task SkittersSurroundBiteBlockAndLeash()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var events = Bootstrap.Services.Get<EventBus>();
        int damaged = 0;
        EventCallback<MechDamaged> onHit = (in MechDamaged _) => damaged++;
        events.Subscribe(onHit);
        try
        {
            enemies.Clear();
            float yaw = mech.BodyYaw;
            var forward = Basis.FromEuler(new Vector3(0, yaw, 0)) * Vector3.Forward;
            float ap0 = mech.GetAP();
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), mech.GlobalPosition + forward * 20f, 30, 4f);

            // Converge, surround, bite.
            SendInput(0f, 0f, yaw);
            await PhysicsFrames(root, 5 * 60);
            AssertThat(enemies.AttackingCount).IsGreater(4); // ~6 fit in the ring around a mech at 1.5× body size
            AssertThat(mech.GetAP()).IsLess(ap0 - 500f);
            AssertThat(damaged).IsGreater(10);
            AssertThat(mech.GetAP()).IsGreaterEqual(0f);
            var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
            AssertThat(hud["damage_arcs"].AsInt32()).IsGreaterEqual(1);
            AssertThat(hud["vignette"].AsSingle()).IsGreater(0f);
            AssertThat((int)root.GetNode("ImpactVfx").Get("mech_hits")).IsGreater(0);

            // Walking forward into the ring: blocked.
            var start = mech.GlobalPosition;
            SendInput(0f, 1f, yaw);
            await PhysicsFrames(root, 60);
            float walked = new Vector2(mech.GlobalPosition.X - start.X, mech.GlobalPosition.Z - start.Z).Length();
            AssertThat(walked).OverrideFailureMessage($"walked {walked:0.00} m through the crowd").IsLess(1.5f);

            // Hold-boost: shoves through.
            start = mech.GlobalPosition;
            SendInput(0f, 1f, yaw, boost: true);
            await PhysicsFrames(root, 60);
            float boosted = new Vector2(mech.GlobalPosition.X - start.X, mech.GlobalPosition.Z - start.Z).Length();
            AssertThat(boosted).OverrideFailureMessage($"boosted {boosted:0.00} m").IsGreater(4f);

            // Leash: the mech gets far away → they return to the flow field.
            SendInput(0f, 0f, yaw);
            mech.Place(mech.GlobalPosition + forward * 70f + new Vector3(0, 2, 0), yaw);
            await PhysicsFrames(root, 10);
            AssertThat(enemies.EngagedCount).IsEqual(0);
            for (int i = 0; i < enemies.Count; i++)
                AssertThat(enemies.State[enemies.ActiveSlot(i)]).IsNotEqual(EnemyState.Attacking);
        }
        finally
        {
            events.Unsubscribe(onHit);
            enemies.Clear();
        }
    }
}
