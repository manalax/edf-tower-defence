namespace Bulwark.Tests.Sim.Mission;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F5.2: wave spawn groups on a timeline, named points, scatter, the cap queue, the count hook (pure).</summary>
#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
[TestSuite]
public class WaveSpawnerTest
{
    private const float Dt = 1f / 30f;

    private static readonly Vector3 North = new(0, 0, -80), West = new(-60, 0, -60), East = new(60, 0, -60);

    private sealed class Rig
    {
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly EnemySim Enemies;
        public readonly WaveSpawner Spawner;
        private long _tick;

        public Rig(int capacity = EnemySim.DefaultCapacity)
        {
            World.SetMap(EnemySimTest.Slope(), null);
            World.SetObjectives(new Vector3(0, 0, 80), 14f, new[] { North, West, East },
                new[] { "north", "west", "east" }, new[] { 8f, 4f, 8f });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter });
            Enemies = new EnemySim(types, World, Events, capacity);
            Spawner = new WaveSpawner(Enemies, World, types);
        }

        /// <summary>Steps only the spawner (enemies stay where they spawned).</summary>
        public void Run(float seconds)
        {
            int n = (int)MathF.Round(seconds / Dt);
            for (int i = 0; i < n; i++) Spawner.SimTick(++_tick, Dt);
        }

        public List<Vector3> Positions()
        {
            var list = new List<Vector3>();
            for (int i = 0; i < Enemies.Count; i++) list.Add(Enemies.Position[Enemies.ActiveSlot(i)]);
            return list;
        }
    }

    private static SpawnGroupStats Group(int count, string point = "north", float start = 0f, float duration = 10f) =>
        new() { EnemyId = "enemy.skitter", Count = count, SpawnPoint = point, StartTime = start, Duration = duration };

    private static WaveStats Wave(params SpawnGroupStats[] groups) => new() { MaxDuration = 120f, Groups = groups };

    [TestCase]
    public void SpreadsAGroupEvenlyOverItsDurationFromItsStartTime()
    {
        var rig = new Rig();
        rig.Spawner.Begin(Wave(Group(100, start: 5f, duration: 10f)));
        AssertThat(rig.Spawner.Remaining).IsEqual(100);
        rig.Run(4.9f);
        AssertThat(rig.Enemies.Count).IsEqual(0);
        rig.Run(5.1f); // t = 10: halfway through
        AssertThat(rig.Enemies.Count).IsBetween(45, 55);
        AssertThat(rig.Spawner.Done).IsFalse();
        rig.Run(5.1f);
        AssertThat(rig.Enemies.Count).IsEqual(100);
        AssertThat(rig.Spawner.Remaining).IsEqual(0);
        AssertThat(rig.Spawner.Done).IsTrue();
    }

    [TestCase]
    public void DurationZeroSpawnsAtOnceWithinThePerTickBudget()
    {
        var rig = new Rig();
        rig.Spawner.Begin(Wave(Group(100, duration: 0f)));
        rig.Run(Dt);
        AssertThat(rig.Enemies.Count).IsEqual(WaveSpawner.MaxSpawnsPerTick);
        rig.Run(Dt);
        AssertThat(rig.Enemies.Count).IsEqual(100);
    }

    [TestCase]
    public void UsesNamedPointsWithinTheirRadiusAndRoundRobinForAny()
    {
        var rig = new Rig();
        rig.Spawner.Begin(Wave(Group(30, "west", duration: 0f)));
        rig.Run(0.2f);
        foreach (var p in rig.Positions())
            AssertThat(new Vector2(p.X - West.X, p.Z - West.Z).Length()).IsLessEqual(4.01f);

        rig.Enemies.Clear();
        rig.Spawner.Begin(Wave(Group(30, "*", duration: 0f)));
        rig.Run(0.2f);
        int n = 0, w = 0, e = 0;
        foreach (var p in rig.Positions())
        {
            if (p.DistanceTo(new Vector3(North.X, p.Y, North.Z)) <= 8.01f) n++;
            else if (p.DistanceTo(new Vector3(West.X, p.Y, West.Z)) <= 4.01f) w++;
            else if (p.DistanceTo(new Vector3(East.X, p.Y, East.Z)) <= 8.01f) e++;
        }
        AssertThat(n).IsEqual(10);
        AssertThat(w).IsEqual(10);
        AssertThat(e).IsEqual(10);
    }

    [TestCase]
    public void ActivePointsMarkWhereAGroupIsSpawning()
    {
        var rig = new Rig();
        rig.Spawner.Begin(Wave(Group(10, "east", start: 1f, duration: 2f)));
        rig.Run(0.5f);
        AssertThat(rig.Spawner.ActivePoints).IsEqual(0UL);
        rig.Run(1f);
        AssertThat(rig.Spawner.ActivePoints).IsEqual(1UL << 2);
        rig.Run(2f);
        AssertThat(rig.Spawner.ActivePoints).IsEqual(0UL);
    }

    [TestCase]
    public void AtTheCapSpawnsWaitAndNoneAreLost()
    {
        var rig = new Rig(capacity: 50);
        rig.Spawner.Begin(Wave(Group(120, duration: 2f)));
        rig.Run(3f);
        AssertThat(rig.Enemies.Count).IsEqual(50);
        AssertThat(rig.Spawner.Remaining).IsEqual(70);
        AssertThat(rig.Enemies.Dropped).IsEqual(0L);
        int total = 50;
        for (int round = 0; round < 10 && !rig.Spawner.Done; round++)
        {
            rig.Enemies.Clear(); // the defenders kill everything
            rig.Run(0.5f);
            total += rig.Enemies.Count;
        }
        AssertThat(total).IsEqual(120);
        AssertThat(rig.Spawner.Done).IsTrue();
        AssertThat(rig.Enemies.Dropped).IsEqual(0L);
    }

    [TestCase]
    public void CountMultiplierScalesEveryGroup()
    {
        var rig = new Rig();
        rig.Spawner.CountMultiplier = 1.5f;
        rig.Spawner.Begin(Wave(Group(10), Group(1, "west")));
        AssertThat(rig.Spawner.GroupTotal(0)).IsEqual(15);
        AssertThat(rig.Spawner.GroupTotal(1)).IsEqual(2); // 1.5 rounds to 2
        rig.Spawner.CountMultiplier = 0.1f;
        rig.Spawner.Begin(Wave(Group(3)));
        AssertThat(rig.Spawner.GroupTotal(0)).IsEqual(1); // never below 1
    }

    [TestCase]
    public void StopDropsPendingSpawns()
    {
        var rig = new Rig();
        rig.Spawner.Begin(Wave(Group(100, duration: 10f)));
        rig.Run(2f);
        int alive = rig.Enemies.Count;
        rig.Spawner.Stop();
        rig.Run(5f);
        AssertThat(rig.Enemies.Count).IsEqual(alive);
        AssertThat(rig.Spawner.Done).IsTrue();
        AssertThat(rig.Spawner.Remaining).IsEqual(0);
    }

    [TestCase]
    public void CheckRefsCatchesUnknownEnemiesAndSpawnPoints()
    {
        var mission = new MissionStats
        {
            Waves = new[] { Wave(Group(5), new SpawnGroupStats { EnemyId = "enemy.nope", Count = 1, SpawnPoint = "south" }) },
        };
        var problems = mission.CheckRefs(id => id == "enemy.skitter", new[] { "north", "west", "east" });
        AssertThat(problems.Count).IsEqual(2);
        AssertThat(string.Join(" ", problems)).Contains("enemy.nope").Contains("south");
        var ok = new MissionStats { Waves = new[] { Wave(Group(5, "*"), Group(5, "")) } };
        AssertThat(ok.CheckRefs(id => id == "enemy.skitter", new[] { "north" }).Count).IsEqual(0);
        var rig = new Rig();
        AssertThrown(() => rig.Spawner.Begin(Wave(Group(5, "south")))).IsInstanceOf<ArgumentException>();
    }

    // ---- MissionSim integration ----

    private sealed class MissionRig
    {
        public readonly GameClock Clock = new();
        public readonly Rig Inner = new();
        public readonly MissionSim Sim;
        public readonly List<WaveCleared> Cleared = new();

        public MissionRig(params WaveStats[] waves)
        {
            var watcher = new MissionFailWatcher(new MechRegistry(), Inner.Events);
            Sim = new MissionSim(Inner.Events) { Enemies = Inner.Enemies, Watcher = watcher, Spawner = Inner.Spawner };
            Sim.Attach();
            Clock.Register(Inner.Enemies, -400);
            Clock.Register(Inner.Spawner, WaveSpawner.TickOrder);
            Clock.Register(Sim, MissionSim.TickOrder);
            Inner.Events.Subscribe((in WaveCleared e) => Cleared.Add(e));
            Sim.Load(new MissionStats { Id = "mission.t", PrepSeconds = 1f, IntermissionSeconds = 1f, Waves = waves });
            Sim.Deploy();
        }

        public void Run(float seconds)
        {
            int n = (int)MathF.Round(seconds / Dt);
            for (int i = 0; i < n; i++) Clock.Advance(Clock.TickDelta);
        }
    }

    [TestCase]
    public void AWaveClearsOnlyAfterItsGroupsAreOutAndDead()
    {
        var m = new MissionRig(Wave(Group(20, start: 2f, duration: 4f)), Wave(Group(5)));
        m.Run(1.1f); // prep over → wave 1
        AssertThat(m.Sim.Phase).IsEqual(MissionPhase.Wave);
        AssertThat(m.Sim.WaveRemaining).IsEqual(20);
        m.Run(1.5f); // nothing out yet, nothing alive: must not clear
        AssertThat(m.Sim.SpawningDone).IsFalse();
        m.Run(MissionSim.ClearGrace);
        AssertThat(m.Sim.Phase).IsEqual(MissionPhase.Wave);
        AssertThat(m.Inner.Enemies.Count).IsGreater(0);
        m.Run(4f);
        AssertThat(m.Sim.SpawningDone).IsTrue();
        AssertThat(m.Sim.WaveRemaining).IsEqual(m.Inner.Enemies.Count);
        m.Inner.Enemies.Clear();
        m.Run(MissionSim.ClearGrace + 0.2f);
        AssertThat(m.Sim.Phase).IsEqual(MissionPhase.Intermission);
        AssertThat(m.Cleared.Count).IsEqual(1);
        AssertThat(m.Cleared[0].Forced).IsFalse();
    }

    [TestCase]
    public void AForcedEndStopsPendingSpawns()
    {
        var m = new MissionRig(Wave(Group(100, duration: 20f)), Wave(Group(5)));
        m.Run(1.1f);
        m.Run(2f);
        AssertThat(m.Inner.Spawner.Remaining).IsGreater(0);
        m.Sim.SkipPhase();
        AssertThat(m.Sim.Phase).IsEqual(MissionPhase.Intermission);
        AssertThat(m.Inner.Spawner.Running).IsFalse();
        int alive = m.Inner.Enemies.Count;
        m.Run(0.5f);
        AssertThat(m.Inner.Enemies.Count).IsEqual(alive);
        m.Run(1f); // intermission over → wave 2 spawns its own group
        AssertThat(m.Sim.CurrentWave).IsEqual(1);
        m.Run(0.2f);
        AssertThat(m.Inner.Spawner.GroupTotal(0)).IsEqual(5);
    }
}
#pragma warning restore GdUnit0501
