namespace Bulwark.Tests.Presentation;

using System;
using System.Linq;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F2.2 in-engine: chunked buckets hold every enemy, inside its chunk, animated and interpolated.</summary>
[TestSuite]
[RequireGodotRuntime]
public class SwarmRendererTest
{
    [TestCase]
    public async Task BucketsHoldEveryEnemyInsideItsChunkAndAnimate()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var renderer = root.GetNode<SwarmRenderer>("EnemyRenderer");
        byte skitter = enemies.Types.TypeIdOf("enemy.skitter");

        // Spread over many chunks.
        var rng = new Random(8);
        for (int i = 0; i < 300; i++) enemies.Spawn(skitter, new Vector3((float)rng.NextDouble() * 260 - 130, 0, (float)rng.NextDouble() * 200 - 140));
        await runner.SimulateFrames(3);

        var buckets = renderer.DebugBuckets();
        AssertThat(buckets.Sum(b => b.Count)).IsEqual(300);
        AssertThat(buckets.Count).IsGreater(4);
        AssertThat(renderer.ActiveChunks).IsEqual(buckets.Count);
        var phases = new System.Collections.Generic.List<float>();
        foreach (var b in buckets)
        {
            for (int i = 0; i < b.Count; i++)
            {
                var (origin, custom) = renderer.DebugInstance(b.Type, b.Chunk, i);
                AssertThat(b.Bounds.HasPoint(origin)).OverrideFailureMessage($"{origin} outside chunk {b.Chunk}").IsTrue();
                AssertThat(custom.Y is >= 0f and < 1f).IsTrue();      // phase
                AssertThat(custom.W is >= -1f and <= 1f).IsTrue();    // tint jitter
                phases.Add(custom.Y);
            }
        }
        AssertThat(phases.Distinct().Count()).IsGreater(250); // not marching in lockstep

        // Still complete after they have walked a while (buckets re-sorted every frame).
        await PhysicsFrames(root, 30);
        AssertThat(renderer.DebugBuckets().Sum(b => b.Count)).IsEqual(300);

        enemies.Clear();
        await runner.SimulateFrames(2);
        AssertThat(renderer.DebugBuckets().Count).IsEqual(0);
        AssertThat(renderer.ActiveChunks).IsEqual(0);
    }

    [TestCase]
    public async Task HitEnemiesFlash()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var renderer = root.GetNode<SwarmRenderer>("EnemyRenderer");
        enemies.Clear();
        try
        {
            ushort id = enemies.Spawn(enemies.Types.TypeIdOf("enemy.skitter"), new Vector3(0, 0, -60));
            await runner.SimulateFrames(2);
            enemies.ApplyDamage(enemies.SlotOf(id), 10f, 0f, Vector3.Forward, 1); // survives
            await runner.SimulateFrames(1);
            var b = renderer.DebugBuckets().Single();
            var (_, custom) = renderer.DebugInstance(b.Type, b.Chunk, 0);
            AssertThat(custom.Z).IsGreater(0f); // hit flash channel
            await PhysicsFrames(root, 12);
            await runner.SimulateFrames(1);
            b = renderer.DebugBuckets().Single();
            AssertThat(renderer.DebugInstance(b.Type, b.Chunk, 0).Custom.Z).IsEqual(0f); // faded
        }
        finally
        {
            enemies.Clear();
        }
    }

    [TestCase]
    public async Task EnemiesCrossingAChunkBorderMoveBuckets()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 5);
        var enemies = Bootstrap.Services.Get<EnemySim>();
        var renderer = root.GetNode<SwarmRenderer>("EnemyRenderer");
        // Chunk borders on the greybox are every 64 m from −256: z = −64 is one. Walking south toward the FOB
        // (along the flow field, so x drifts: compare against the enemy's actual position).
        enemies.Clear();
        try
        {
            ushort id = enemies.Spawn(enemies.Types.TypeIdOf("enemy.skitter"), new Vector3(0, 0, -68));
            await runner.SimulateFrames(2);
            int chunkBefore = renderer.DebugBuckets().Single().Chunk;
            int frames = 0;
            while (enemies.Position[enemies.SlotOf(id)].Z < -62f && frames++ < 200) await PhysicsFrames(root, 1);
            await runner.SimulateFrames(2);
            int chunkAfter = renderer.DebugBuckets().Single().Chunk;
            var p = enemies.Position[enemies.SlotOf(id)];
            AssertThat(chunkAfter).IsNotEqual(chunkBefore);
            AssertThat(chunkAfter).IsEqual(renderer.Chunks!.IndexOf(p.X, p.Z));
        }
        finally
        {
            enemies.Clear();
        }
    }
}
