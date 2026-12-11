namespace Bulwark.Tests.Sim.Combat;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using Godot;

/// <summary>Pure combat rig: flat-ish terrain, enemies, corpses, a player projectile pool wired for damage.</summary>
internal sealed class CombatRig
{
    public const float Dt = 1f / 30f;

    public readonly SimWorld World = new();
    public readonly EventBus Events = new();
    public readonly EnemySim Enemies;
    public readonly CorpseSim Corpses;
    public readonly ProjectilePool Pool = new(1024);
    public readonly ProjectileSystem Projectiles;
    public readonly List<EnemyKilled> Kills = new(8192);
    public readonly List<CorpseGibbed> Gibs = new(8192);

    public CombatRig(bool goal = true)
    {
        World.SetMap(EnemySimTest.Slope(), null);
        World.SetObjectives(goal ? new Vector3(0, 0, 80) : null, 14f, new[] { new Vector3(0, 0, -80) });
        var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter });
        Enemies = new EnemySim(types, World, Events);
        Corpses = new CorpseSim(types, World, Events) { Enemies = Enemies };
        Enemies.Piles = Corpses;
        Projectiles = new ProjectileSystem(Pool, World, Events, collideWithStatics: false)
        {
            Combat = new CombatTargets { Enemies = Enemies, Corpses = Corpses },
        };
        Events.Subscribe((in EnemyKilled e) => Kills.Add(e));
        Events.Subscribe((in CorpseGibbed e) => Gibs.Add(e));
    }

    /// <summary>One sim tick in clock order: enemies, corpses, projectiles.</summary>
    public void Tick()
    {
        Enemies.Step(Dt);
        Corpses.Step(Dt);
        Projectiles.Step(Dt);
    }

    /// <summary>Steps only projectiles until the pool is empty (a shot resolves), at most 30 ticks.</summary>
    public void Resolve()
    {
        for (int i = 0; i < 30 && Pool.Count > 0; i++) Projectiles.Step(Dt);
    }

    public void Ticks(int n)
    {
        for (int i = 0; i < n; i++) Tick();
    }

    public void Fire(Vector3 from, Vector3 dir, float damage, float speed = 380f, float impulse = 1.5f, float splash = 0f, int owner = 1) =>
        Pool.Spawn(new ProjectileSpawn
        {
            Position = from, Velocity = dir.Normalized() * speed, Lifetime = 2f, Damage = damage, OwnerId = owner,
            Impulse = impulse, SplashRadius = splash,
        });

    public float Ground(float x, float z) => World.HeightField!.Sample(x, z);
}
