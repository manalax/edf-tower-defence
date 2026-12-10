namespace Bulwark.Tests.Sim.Projectiles;

using System;
using System.Collections.Generic;
using Bulwark.Sim.Projectiles;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

[TestSuite]
public class ProjectilePoolTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private static ProjectileSpawn At(float x, int owner = 0) =>
        new() { Position = new Vector3(x, 0, 0), Velocity = Vector3.Forward, Lifetime = 1f, OwnerId = owner };

    [TestCase]
    public void SpawnStoresDataAndCounts()
    {
        var pool = new ProjectilePool(4);
        int s = pool.Spawn(new ProjectileSpawn
        {
            Position = new Vector3(1, 2, 3), Velocity = new Vector3(0, 0, -400), GravityFactor = 0.5f,
            Lifetime = 2f, Damage = 120f, DamageType = 1, VisualId = 3, OwnerId = 7, FirstStep = 0.01f,
        });
        AssertThat(pool.Count).IsEqual(1);
        AssertThat(pool.IsAlive(s)).IsTrue();
        AssertThat(pool.Position[s] == new Vector3(1, 2, 3)).IsTrue();
        AssertThat(pool.PrevPosition[s] == new Vector3(1, 2, 3)).IsTrue();
        AssertThat(pool.Velocity[s].Z).IsEqual(-400f);
        AssertThat(pool.GravityFactor[s]).IsEqual(0.5f);
        AssertThat(pool.TimeLeft[s]).IsEqual(2f);
        AssertThat(pool.Damage[s]).IsEqual(120f);
        AssertThat(pool.DamageType[s]).IsEqual((byte)1);
        AssertThat(pool.VisualId[s]).IsEqual((byte)3);
        AssertThat(pool.OwnerId[s]).IsEqual(7);
        AssertThat(pool.FirstStep[s]).IsEqual(0.01f);
    }

    [TestCase]
    public void FullPoolDropsSpawns()
    {
        var pool = new ProjectilePool(2);
        pool.Spawn(At(0));
        pool.Spawn(At(1));
        AssertThat(pool.Spawn(At(2))).IsEqual(-1);
        AssertThat(pool.Dropped).IsEqual(1L);
        AssertThat(pool.Count).IsEqual(2);
    }

    [TestCase]
    public void FreeSwapRemovesAndReusesSlots()
    {
        var pool = new ProjectilePool(8);
        var slots = new List<int>();
        for (int i = 0; i < 5; i++) slots.Add(pool.Spawn(At(i, owner: i)));
        pool.Free(slots[1]);
        pool.Free(slots[3]);
        AssertThat(pool.Count).IsEqual(3);

        var owners = new HashSet<int>();
        for (int i = 0; i < pool.Count; i++) owners.Add(pool.OwnerId[pool.ActiveSlot(i)]);
        AssertThat(owners).ContainsExactlyInAnyOrder(0, 2, 4);
        AssertThat(pool.IsAlive(slots[1])).IsFalse();

        int reused = pool.Spawn(At(9, owner: 9));
        AssertThat(reused == slots[1] || reused == slots[3]).IsTrue();
        AssertThrown(() => pool.Free(slots[1] == reused ? slots[3] : slots[1])).IsInstanceOf<InvalidOperationException>();
    }

    [TestCase]
    public void ClearEmptiesThePool()
    {
        var pool = new ProjectilePool(3);
        pool.Spawn(At(0));
        pool.Spawn(At(1));
        pool.Clear();
        AssertThat(pool.Count).IsEqual(0);
        for (int i = 0; i < 3; i++) AssertThat(pool.Spawn(At(i))).IsGreaterEqual(0);
    }

    [TestCase]
    public void SpawnAndFreeDoNotAllocate()
    {
        var pool = new ProjectilePool(256);
        var spawn = At(0);
        for (int i = 0; i < 256; i++) pool.Spawn(spawn);
        while (pool.Count > 0) pool.Free(pool.ActiveSlot(0));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int round = 0; round < 100; round++)
        {
            for (int i = 0; i < 256; i++) pool.Spawn(spawn);
            while (pool.Count > 0) pool.Free(pool.ActiveSlot(pool.Count - 1));
        }
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
#pragma warning restore GdUnit0501
}
