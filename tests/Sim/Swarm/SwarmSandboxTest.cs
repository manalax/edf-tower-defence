namespace Bulwark.Tests.Sim.Swarm;

using System;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.1 in-engine: debug keys spawn/clear the swarm, it walks to the FOB, renders, and is lockable.</summary>
[TestSuite]
[RequireGodotRuntime]
public class SwarmSandboxTest
{
    [TestCase]
    public async Task DebugKeysSpawnWalkAndClear()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var world = Bootstrap.Services.Get<SimWorld>();
        var renderer = root.GetNode<SwarmRenderer>("EnemyRenderer");
        AssertThat(world.SpawnPoints.Length).IsGreaterEqual(1);
        AssertThat(world.Goal.HasValue).IsTrue();

        runner.SimulateKeyPressed(Key.F6);
        await PhysicsFrames(root, 4);
        AssertThat(enemies.Count).IsEqual(100);
        var spawn = world.SpawnPoints[0];
        for (int k = 0; k < enemies.Count; k++)
        {
            var p = enemies.Position[enemies.ActiveSlot(k)];
            AssertThat(new Vector2(p.X - spawn.X, p.Z - spawn.Z).Length()).IsLess(SwarmCommands.BurstScatter + 8f);
        }

        await PhysicsFrames(root, 60);
        var goal = world.Goal!.Value;
        float dotSum = 0f;
        for (int k = 0; k < enemies.Count; k++)
        {
            int s = enemies.ActiveSlot(k);
            var v = enemies.Velocity[s];
            var toGoal = new Vector2(goal.X - enemies.Position[s].X, goal.Z - enemies.Position[s].Z).Normalized();
            dotSum += new Vector2(v.X, v.Z).Normalized().Dot(toGoal); // heading south (separation spreads them a little)
            var hf = world.HeightField!;
            AssertThat(MathF.Abs(enemies.Position[s].Y - (hf.Sample(enemies.Position[s].X, enemies.Position[s].Z) + enemies.Types[enemies.TypeId[s]].Height))).IsLess(0.01f);
        }
        AssertThat(dotSum / enemies.Count).IsGreater(0.85f); // bigger bodies (1.5×) spread wider
        AssertThat(renderer.VisibleInstances).IsEqual(100);

        runner.SimulateKeyPress(Key.Shift);
        runner.SimulateKeyPressed(Key.F6);
        runner.SimulateKeyRelease(Key.Shift);
        await PhysicsFrames(root, 4);
        AssertThat(enemies.Count).IsEqual(600);
        AssertThat(renderer.VisibleInstances).IsEqual(600);

        runner.SimulateKeyPressed(Key.F7);
        await PhysicsFrames(root, 4);
        AssertThat(enemies.Count).IsEqual(0);
        AssertThat(renderer.VisibleInstances).IsEqual(0);
    }

    [TestCase]
    public async Task EnemiesAttackTheFob()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("Mech").Free(); // the FOB is the only target nearby
        await PhysicsFrames(root, 5);
        Bootstrap.ResetMissionState();
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var fob = Bootstrap.Services.Get<Bulwark.Sim.Td.FobSim>();
        var goal = fob.Position;
        enemies.SpawnBurst(enemies.Types.TypeIdOf("enemy.skitter"), goal + new Vector3(0, 0, -30), 50, 6f);
        await PhysicsFrames(root, 5 * 60);
        // F3.1 replaced the crowd-at-the-ring stop-gap: enemies go for the bunker walls and bite them.
        AssertThat(enemies.AtGoalCount).IsEqual(0);
        AssertThat(enemies.AttackingCount).IsGreater(6); // fewer fit along the walls at 1.5× body size
        AssertThat(fob.Hp).IsLess(fob.Stats.MaxHp);
        for (int k = 0; k < enemies.Count; k++)
        {
            int s = enemies.ActiveSlot(k);
            float d = Bulwark.Sim.Combat.AggroGeometry.CoreDistance(goal, fob.Stats.HalfExtents, enemies.Position[s]);
            AssertThat(d).IsGreater(0.5f); // never inside the bunker
        }
        enemies.Clear();
        Bootstrap.ResetMissionState();
    }

    [TestCase]
    public async Task MechCanSoftLockAnEnemy()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free(); // only the enemy as a candidate
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        ushort id = enemies.Spawn(enemies.Types.TypeIdOf("enemy.skitter"), mech.GlobalPosition + new Vector3(2, 0, -25));
        var head = mech.GlobalPosition + mech.Assembly!.Body.HeadCameraOffset;
        for (int f = 0; f < 30; f++)
        {
            int s = enemies.SlotOf(id);
            var d = enemies.Position[s] - head;
            SendInput(0f, 0f, MathF.Atan2(-d.X, -d.Z), MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), aimPoint: enemies.Position[s]);
            await PhysicsFrames(root, 1);
        }
        AssertThat(mech.GetPrimaryTargetId()).IsEqual((int)id);
        enemies.Clear();
    }
}
