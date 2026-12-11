namespace Bulwark.Tests.Sim.Projectiles;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>
/// F2.7 AC in-engine: Spitter volleys mostly hit a stationary mech, and a sideways quick-boost after each launch
/// makes most of them miss. Globs render and splat.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SpitterDodgeTest
{
    [TestCase(Timeout = 180000)]
    public async Task VolleysHitStandingStillAndMissADodge()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var globs = Bootstrap.Services.Get<EnemyProjectiles>();
        var events = Bootstrap.Services.Get<EventBus>();
        long launches = 0, globDamage = 0;
        long lastLaunchFrame = -1000, frame = 0;
        EventCallback<EnemyProjectileLaunched> onLaunch = (in EnemyProjectileLaunched _) => { launches++; lastLaunchFrame = frame; };
        EventCallback<MechDamaged> onHit = (in MechDamaged _) => globDamage++; // Spitters don't bite: every hit is a glob
        events.Subscribe(onLaunch);
        events.Subscribe(onHit);
        try
        {
            enemies.Clear();
            globs.Clear();
            float yaw = mech.BodyYaw;
            var forward = Basis.FromEuler(new Vector3(0, yaw, 0)) * Vector3.Forward;
            var right = Basis.FromEuler(new Vector3(0, yaw, 0)) * Vector3.Right;
            byte spitter = enemies.Types.TypeIdOf("enemy.spitter");
            for (int i = 0; i < 10; i++) enemies.Spawn(spitter, mech.GlobalPosition + forward * 40f + right * (i - 4.5f) * 3f);
            SendInput(0f, 0f, yaw);

            // Phase 1: stand still for three volleys.
            async Task Frames(int n)
            {
                for (int k = 0; k < n; k++) { frame++; await PhysicsFrames(root, 1); }
            }
            // Exactly three volleys of ten, counted from spawn, then let them land (before the fourth leaves).
            for (int k = 0; k < 1200 && launches < 30; k++) await Frames(1);
            await Frames(75);
            long standLaunches = launches, standHits = globDamage;
            AssertThat(standLaunches).IsGreaterEqual(25);
            float standRate = standHits / (float)standLaunches;
            AssertThat(standRate).OverrideFailureMessage($"standing: {standHits}/{standLaunches} hit").IsGreaterEqual(0.7f);

            // Phase 2: quick-boost sideways right after each volley leaves (alternating sides).
            long l1 = launches, h1 = globDamage;
            int volleys = 0;
            float side = 1f;
            while (volleys < 3)
            {
                long before = launches;
                for (int k = 0; k < 400 && launches == before; k++) await Frames(1);
                await Frames(8); // the rest of the volley leaves
                SendInput(side, 0f, yaw, quickBoost: true);
                await Frames(2);
                SendInput(side, 0f, yaw);
                await Frames(40);
                SendInput(0f, 0f, yaw);
                await Frames(20); // let stragglers land
                side = -side;
                volleys++;
            }
            await Frames(60);
            long dodgeLaunches = launches - l1, dodgeHits = globDamage - h1;
            float missRate = 1f - dodgeHits / (float)Math.Max(1, dodgeLaunches);
            Console.WriteLine($"SPITTER_DODGE standing {standHits}/{standLaunches} hit ({standRate:P0}); dodging {dodgeHits}/{dodgeLaunches} hit (miss {missRate:P0})");
            AssertThat(missRate).OverrideFailureMessage($"dodging: {dodgeHits}/{dodgeLaunches} hit").IsGreaterEqual(0.8f);

            // Presentation: globs were drawn and splatted.
            AssertThat((int)root.GetNode("ImpactVfx").Get("glob_splats")).IsGreater(0);
            AssertThat(globs.TotalLaunched).IsGreater(0);
        }
        finally
        {
            events.Unsubscribe(onLaunch);
            events.Unsubscribe(onHit);
            enemies.Clear();
            globs.Clear();
        }
    }
}
