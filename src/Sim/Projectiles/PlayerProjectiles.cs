namespace Bulwark.Sim.Projectiles;

using Bulwark.Core;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;

/// <summary>The player projectile pool and its system, as one service (enemy projectiles get their own in F2.7).</summary>
public sealed class PlayerProjectiles
{
    public const int Capacity = 4096;

    public PlayerProjectiles(SimWorld world, EventBus? events, TargetRegistry? targets = null, int capacity = Capacity)
    {
        Pool = new ProjectilePool(capacity);
        System = new ProjectileSystem(Pool, world, events, collideWithStatics: true, targets: targets);
    }

    public ProjectilePool Pool { get; }

    public ProjectileSystem System { get; }
}
