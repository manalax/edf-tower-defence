namespace Bulwark.Tests.Sim.Td;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F3.1 in-engine: Skitters bite the greybox FOB, the turret kills some, the HUD shows FOB HP and the
/// alert; destroying the FOB explodes it and fails the mission with "FOB destroyed".</summary>
[TestSuite]
[RequireGodotRuntime]
public class FobSandboxTest
{
    [TestCase(Timeout = 120000)]
    public async Task SwarmBitesTheFobTurretFightsBackDefeatOnZero()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        Bootstrap.ResetMissionState();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var fob = Bootstrap.Services.Get<FobSim>();
        var kills = Bootstrap.Services.Get<KillStats>();
        int failed = 0;
        string cause = "";
        var events = Bootstrap.Services.Get<EventBus>();
        EventCallback<MissionFailed> onFail = (in MissionFailed e) => { failed++; cause = e.Cause; };
        events.Subscribe(onFail);
        try
        {
            for (int i = 0; i < 120 && !fob.Active; i++) await PhysicsFrames(root, 1);
            AssertThat(fob.Active).OverrideFailureMessage($"FOB inactive; goal={Bootstrap.Services.Get<Bulwark.Sim.World.SimWorld>().Goal}").IsTrue();
            var hf = HeightField();
            var away = fob.Position + new Vector3(60, 0, -90);
            await PlaceOnTerrain(mech, hf, away.X, away.Z, 0f); // out of the swarm's way, keeps the HUD alive

            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), fob.Position + new Vector3(0, 0, -28), 40, 5f);
            await PhysicsFrames(root, 6 * 60);
            AssertThat(fob.Hp).IsLess(fob.Stats.MaxHp);
            AssertThat(kills.KillsBy(FobSim.OwnerId)).OverrideFailureMessage($"shots={fob.TurretShots} target={fob.TurretTargetNetId} yaw={fob.TurretYaw:0.00} pitch={fob.TurretPitch:0.00} turret={fob.TurretPosition} fob={fob.Position} enemies={enemies.Count} kills={kills.Total}").IsGreater(0);
            var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
            AssertThat(hud["fob_fraction"].AsSingle()).IsEqualApprox(fob.Hp / fob.Stats.MaxHp, 0.03f);
            AssertThat(hud["fob_turret_alive"].AsBool()).IsTrue();
            AssertThat((string[])hud["warnings"].AsStringArray()).Contains("FOB UNDER ATTACK");
            AssertThat(hud["fob_arc"].AsBool()).IsTrue();
            AssertThat((int)root.GetNode("ImpactVfx").Get("fob_hits")).IsGreater(0);

            // Destroy it: explosion, wreck, then the fail after the beat.
            fob.Fob.ApplyDamage(new DamageResult(1e6f, 0f), fob.Position, Vector3.Forward, 0);
            await PhysicsFrames(root, 5);
            AssertThat((int)root.GetNode("ImpactVfx").Get("fob_explosions")).IsEqual(1);
            AssertThat(root.GetNode<FobView>("FobView").Wrecked).IsTrue();
            var tree = root.GetTree();
            for (int i = 0; i < 300 && failed == 0; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(failed).IsEqual(1);
            AssertThat(cause).IsEqual(MissionFailWatcher.FobDestroyedCause);
            AssertThat(tree.Paused).IsTrue();
            for (int i = 0; i < 5; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            var fail = (Godot.Collections.Dictionary)root.GetNode("FailScreen").Get("state");
            AssertThat(fail["cause"].AsString()).IsEqual(MissionFailWatcher.FobDestroyedCause);
        }
        finally
        {
            events.Unsubscribe(onFail);
            root.GetTree().Paused = false;
            enemies.Clear();
            Bootstrap.ResetMissionState();
        }
    }
}
