namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F4.2 in-engine: in Command View the mech holds, turns to and kills enemies behind it (arms only, no
/// boost), skips targets behind cover, warns on damage; M releases it.</summary>
[TestSuite]
[RequireGodotRuntime]
public class HoldModeTest
{
    [TestCase(Timeout = 120000)]
    public async Task HoldsTurnsKillsWarnsAndReleases()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var kills = Bootstrap.Services.Get<KillStats>();
        var hf = HeightField();
        try
        {
            await PhysicsFrames(root, 10);
            await PlaceOnTerrain(mech, hf, 0f, -40f, 0f); // open ground, facing −Z
            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 4);
            AssertThat(mech.HoldMode).IsTrue();

            // Skitters 30 m behind (+Z): it turns around and kills them with its arms.
            int shoulder = mech.GetAmmo(2);
            float yaw0 = mech.BodyYaw;
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), mech.GlobalPosition + new Vector3(0, 0, 30), 8, 3f);
            bool boosted = false;
            for (int i = 0; i < 6 * 60 && kills.KillsBy(mech.PeerId) < 3; i++)
            {
                await PhysicsFrames(root, 1);
                boosted |= mech.IsBoosting;
            }
            AssertThat(kills.KillsBy(mech.PeerId)).IsGreaterEqual(3);
            AssertThat(MathF.Abs(Mathf.AngleDifference(yaw0, mech.BodyYaw))).IsGreater(Mathf.DegToRad(90f));
            AssertThat(mech.GetAmmo(2)).IsEqual(shoulder);
            AssertThat(boosted).IsFalse();
            enemies.Clear();

            // Damage warning in the Command View HUD; urgent below 30 % AP.
            mech.ApplyDamage(new DamageResult(500f, 0f), mech.GlobalPosition, Vector3.Forward, 0);
            await PhysicsFrames(root, 3);
            var hud = (Godot.Collections.Dictionary)root.GetNode("CommandViewHud").Get("state");
            AssertThat(hud["mech_alert"].AsBool()).IsTrue();
            AssertThat(hud["mech_critical"].AsBool()).IsFalse();
            mech.ApplyDamage(new DamageResult(mech.GetAP() - 0.2f * mech.GetMaxAP(), 0f), mech.GlobalPosition, Vector3.Forward, 0);
            await PhysicsFrames(root, 3);
            hud = (Godot.Collections.Dictionary)root.GetNode("CommandViewHud").Get("state");
            AssertThat(hud["mech_critical"].AsBool()).IsTrue();

            // Line of sight: an enemy straight across the FOB bunker is not engaged.
            var fob = Bootstrap.Services.Get<FobSim>();
            await PlaceOnTerrain(mech, hf, fob.Position.X, fob.Position.Z + 7f + 12f, 0f);
            await PhysicsFrames(root, 5);
            long shots = mech.ShotsFired;
            enemies.Spawn(enemies.Types.TypeIdOf("enemy.skitter"), new Vector3(fob.Position.X, 0, fob.Position.Z - 7f - 5f));
            await PhysicsFrames(root, 12);
            AssertThat(mech.HoldTargetNetId).IsEqual(0);
            AssertThat(mech.ShotsFired).IsEqual(shots);
            enemies.Clear();

            // M: back to the pilot; no auto-fire with enemies around.
            runner.SimulateKeyPressed(Key.M);
            await PhysicsFrames(root, 4);
            AssertThat(mech.HoldMode).IsFalse();
            await PlaceOnTerrain(mech, hf, 0f, -40f, 0f);
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), mech.GlobalPosition + new Vector3(0, 0, 25), 6, 3f);
            shots = mech.ShotsFired;
            await PhysicsFrames(root, 60);
            AssertThat(mech.ShotsFired).IsEqual(shots);
        }
        finally
        {
            Bootstrap.CommandViewActive = false;
            enemies.Clear();
            Bootstrap.ResetMissionState();
        }
    }
}
