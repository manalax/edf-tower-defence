namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.9 in-engine: 0 AP → Downed (collapse, enemies lose interest), the solo fail after the 3 s beat
/// freezes the world and shows the fail screen; a debug repair in the beat cancels.</summary>
[TestSuite]
[RequireGodotRuntime]
public class DownedTest
{
    private static void SendMech(DebugMechAction a) => Bootstrap.Services.Get<CommandSender>().Send(new DebugMechCommand { Action = a });

    private static (Node Root, MechController Mech) Setup(ISceneRunner runner)
    {
        Bootstrap.ResetMissionState();
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free();
        return (root, mech);
    }

    [TestCase(Timeout = 120000)]
    public async Task DownedAtZeroApThenTheSoloMissionFails()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Setup(runner);
        var events = Bootstrap.Services.Get<EventBus>();
        var mission = Bootstrap.Services.Get<MissionFailWatcher>();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        int downed = 0, failed = 0;
        EventCallback<PlayerDowned> onDowned = (in PlayerDowned _) => downed++;
        EventCallback<MissionFailed> onFailed = (in MissionFailed _) => failed++;
        events.Subscribe(onDowned);
        events.Subscribe(onFailed);
        try
        {
            await PhysicsFrames(root, 10);
            float yaw = mech.BodyYaw;
            var forward = Basis.FromEuler(new Vector3(0, yaw, 0)) * Vector3.Forward;
            enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), mech.GlobalPosition + forward * 12f, 20, 3f);
            await PhysicsFrames(root, 3 * 60);
            AssertThat(enemies.AttackingCount).IsGreater(3);

            // Real damage path: hits that take the last AP.
            mech.ApplyDamage(new DamageResult(mech.GetAP() + 5f, 0f), mech.GlobalPosition, forward, 0);
            AssertThat(downed).IsEqual(1);
            AssertThat(mech.IsMechDowned()).IsTrue();
            AssertThat(mech.GetAP()).IsEqual(0f);
            AssertThat(((IAggroTarget)mech).IsAlive).IsFalse();
            AssertThat(mech.TumbleBody).IsNotNull();
            float ap = mech.GetAP();
            mech.ApplyDamage(new DamageResult(100f, 50f), mech.GlobalPosition, forward, 0); // ignored now
            AssertThat(mech.GetAP()).IsEqual(ap);

            await PhysicsFrames(root, 60);
            AssertThat(mission.State).IsEqual(MissionState.FailPending);
            AssertThat(mech.GetNode<Node3D>("Visual/Head/Visor").Visible).IsFalse();
            AssertThat(enemies.AttackingCount).IsEqual(0); // nothing left to bite
            var hud = (Godot.Collections.Dictionary)root.GetNode("Hud").Call("get_state");
            AssertThat((string[])hud["warnings"].AsStringArray()).Contains("DOWNED");
            AssertThat((int)root.GetNode("ImpactVfx").Get("mech_downs")).IsEqual(1);
            var fail = (Godot.Collections.Dictionary)root.GetNode("FailScreen").Get("state");
            AssertThat(fail.ContainsKey("countdown_text")).IsTrue();

            // Shooting / moving does nothing while Downed.
            long shots = mech.ShotsFired;
            SendInput(0f, 1f, yaw, fireRight: true);
            await PhysicsFrames(root, 30);
            AssertThat(mech.ShotsFired).IsEqual(shots);

            // The 3 s beat runs out → fail, world frozen, fail screen up.
            var tree = root.GetTree();
            for (int i = 0; i < 300 && failed == 0; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(failed).IsEqual(1);
            AssertThat(mission.State).IsEqual(MissionState.Failed);
            AssertThat(tree.Paused).IsTrue();
            for (int i = 0; i < 5; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            fail = (Godot.Collections.Dictionary)root.GetNode("FailScreen").Get("state");
            AssertThat(fail["visible"].AsBool()).IsTrue();
            AssertThat(fail["cause"].AsString()).IsEqual(MissionFailWatcher.AllDownedCause);
            long tick = Bootstrap.Services.Get<GameClock>().Tick;
            for (int i = 0; i < 10; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(Bootstrap.Services.Get<GameClock>().Tick).IsEqual(tick); // sim frozen
        }
        finally
        {
            events.Unsubscribe(onDowned);
            events.Unsubscribe(onFailed);
            root.GetTree().Paused = false;
            Bootstrap.ResetMissionState();
        }
    }

    [TestCase(Timeout = 120000)]
    public async Task DebugRepairInTheBeatCancelsTheFail()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Setup(runner);
        var mission = Bootstrap.Services.Get<MissionFailWatcher>();
        try
        {
            await PhysicsFrames(root, 10);
            var events = Bootstrap.Services.Get<EventBus>();
            string rejects = "";
            EventCallback<CommandRejected> onRej = (in CommandRejected e) => rejects += e.ToString();
            events.Subscribe(onRej);
            SendMech(DebugMechAction.Down);
            await PhysicsFrames(root, 4);
            events.Unsubscribe(onRej);
            AssertThat(rejects).IsEqual("");
            AssertThat(mech.IsMechDowned()).IsTrue();
            AssertThat(mission.State).IsEqual(MissionState.FailPending);
            await PhysicsFrames(root, 90); // 1.5 s into the beat
            SendMech(DebugMechAction.Repair);
            await PhysicsFrames(root, 4);
            AssertThat(mech.IsMechDowned()).IsFalse();
            AssertThat(mech.GetAP()).IsEqual(mech.GetMaxAP());
            AssertThat(mission.State).IsEqual(MissionState.Running);
            AssertThat(mech.GetNode<Node3D>("Visual/Head/Visor").Visible).IsTrue();
            for (int i = 0; i < 120 && mech.IsKnockedDown(); i++) await PhysicsFrames(root, 1);
            AssertThat(mech.IsKnockedDown()).IsFalse(); // stood back up
            AssertThat(mech.TumbleBody).IsNull();
            await PhysicsFrames(root, 200);
            AssertThat(mission.State).IsEqual(MissionState.Running);
            AssertThat(root.GetTree().Paused).IsFalse();
        }
        finally
        {
            root.GetTree().Paused = false;
            Bootstrap.ResetMissionState();
        }
    }
}
