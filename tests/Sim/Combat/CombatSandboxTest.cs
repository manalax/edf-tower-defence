namespace Bulwark.Tests.Sim.Combat;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.5 AC in-engine: the machine gun mows down a swarm, the kill counter increments, corpses pile
/// on the terrain and gib into gore when shot.</summary>
[TestSuite]
[RequireGodotRuntime]
public class CombatSandboxTest
{
    private static Vector3 Head(MechController mech) =>
        mech.GlobalPosition + Basis.FromEuler(new Vector3(0, mech.BodyYaw, 0)) * mech.Assembly!.Body.HeadCameraOffset;

    private static void Aim(MechController mech, Vector3 point, bool fireLeft)
    {
        var d = point - Head(mech);
        SendInput(0f, 0f, MathF.Atan2(-d.X, -d.Z), MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), aimPoint: point, fireLeft: fireLeft);
    }

    [TestCase(Timeout = 120000)]
    public async Task MachineGunMowsDownASwarm()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var corpses = Bootstrap.Services.Get<CorpseSim>();
        var kills = Bootstrap.Services.Get<KillStats>();
        var world = Bootstrap.Services.Get<SimWorld>();
        var events = Bootstrap.Services.Get<EventBus>();
        int killEvents = 0;
        EventCallback<EnemyKilled> onKill = (in EnemyKilled _) => killEvents++;
        events.Subscribe(onKill);
        try
        {
            enemies.Clear();
            corpses.Clear();
            kills.Reset();
            var points = Bootstrap.Services.Get<Bulwark.Sim.Td.TeamPoints>();
            points.Reset(500);
            int maxPopups = 0;
            var forward = Basis.FromEuler(new Vector3(0, mech.BodyYaw, 0)) * Vector3.Forward;
            var centre = mech.GlobalPosition + forward * 35f;
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), centre, 60, 7f);
            await PhysicsFrames(root, 2);

            // Fire the MG (left arm) for 7 s, re-aiming at the nearest live enemy (soft-lock helps too).
            for (int f = 0; f < 7 * 60 && enemies.Count > 0; f++)
            {
                if (f % 3 == 0)
                {
                    int best = -1;
                    float bestD = float.MaxValue;
                    for (int i = 0; i < enemies.Count; i++)
                    {
                        int s = enemies.ActiveSlot(i);
                        float d = enemies.Position[s].DistanceSquaredTo(mech.GlobalPosition);
                        if (d < bestD) { bestD = d; best = s; }
                    }
                    if (best >= 0) Aim(mech, enemies.Position[best], fireLeft: true);
                }
                if (f % 20 == 0)
                {
                    var st = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
                    maxPopups = Math.Max(maxPopups, st["point_popups"].AsInt32());
                }
                await PhysicsFrames(root, 1);
            }
            Aim(mech, centre, fireLeft: false);
            await PhysicsFrames(root, 10);

            var boot = root.GetNode<Bootstrap>("/root/Bootstrap");
            AssertThat(kills.Total).OverrideFailureMessage($"{kills.Total}/60 killed").IsGreaterEqual(40);
            AssertThat(kills.Total).IsEqual(killEvents);
            AssertThat(kills.KillsBy(mech.PeerId)).IsEqual(kills.Total);
            AssertThat(boot.GetKills()).IsEqual(kills.Total);
            var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
            AssertThat(hud["kills_text"].AsString()).IsEqual(kills.Total.ToString());

            // Team points (F3.2): every kill paid 5 into the shared pool, the HUD shows it, own kills popped up.
            AssertThat(points.Balance).IsEqual(500 + 5 * kills.Total);
            AssertThat(points.EarnedBy(mech.PeerId)).IsEqual(5L * kills.Total);
            AssertThat(hud["points_text"].AsString()).IsEqual(points.Balance.ToString());
            AssertThat(maxPopups).IsGreater(0);

            // Bodies lie on the terrain (or on each other), never below it.
            AssertThat(corpses.Count).IsGreater(20);
            var hf = world.HeightField!;
            for (int i = 0; i < corpses.Count; i++)
            {
                var p = corpses.Position[corpses.ActiveSlot(i)];
                AssertThat(p.Y).IsGreaterEqual(hf.Sample(p.X, p.Z) + 0.2f);
            }
            AssertThat(root.GetNode<CorpseRenderer>("CorpseRenderer").VisibleInstances).IsEqual(corpses.Count);

            // Shoot the pile: corpses get knocked around and gib into gore. Clear the survivors first: since F2.6
            // they crowd the mech and would soak up the rounds.
            enemies.Clear();
            await PhysicsFrames(root, 2);
            var gore = root.GetNode("GoreVfx");
            int gibsBefore = (int)corpses.TotalGibbed;
            var target = corpses.Position[corpses.ActiveSlot(0)];
            for (int f = 0; f < 120 && corpses.TotalGibbed - gibsBefore < 3; f++)
            {
                if (f % 3 == 0 && corpses.Count > 0) target = corpses.Position[corpses.ActiveSlot(0)];
                Aim(mech, target, fireLeft: true);
                await PhysicsFrames(root, 1);
            }
            Aim(mech, target, fireLeft: false);
            await PhysicsFrames(root, 3);
            AssertThat(corpses.TotalGibbed - gibsBefore).IsGreaterEqual(1);
            AssertThat((int)gore.Get("gibs")).IsGreaterEqual(1);
        }
        finally
        {
            events.Unsubscribe(onKill);
            enemies.Clear();
            corpses.Clear();
        }
    }
}
