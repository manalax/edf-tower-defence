namespace Bulwark.Presentation;

using Bulwark.Core;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>
/// Re-emits combat sim events as Godot signals for GDScript VFX glue (F2.5): a gore burst when a corpse gibs,
/// a smaller one when an enemy dies. Presentation only.
/// </summary>
public partial class CombatEventRelay : Node
{
    [Signal] public delegate void CorpseGibbedEventHandler(Vector3 position, Vector3 velocity);

    [Signal] public delegate void EnemyKilledEventHandler(Vector3 position, Vector3 velocity);

    /// <summary>An enemy glob splatted (F2.7): acid splash VFX. surface = EnemyImpactSurface.</summary>
    [Signal] public delegate void GlobImpactEventHandler(Vector3 position, Vector3 normal, int surface);

    /// <summary>A mech was bitten/hit (F2.6): spark VFX.</summary>
    [Signal] public delegate void MechHitEventHandler(Vector3 position, Vector3 direction, float amount);

    /// <summary>A mech went Downed (F2.9): spark/smoke burst.</summary>
    [Signal] public delegate void MechDownedEventHandler(Vector3 position);

    /// <summary>The FOB took a hit (F3.1): sparks on its wall.</summary>
    [Signal] public delegate void FobHitEventHandler(Vector3 position, Vector3 direction, float amount);

    /// <summary>The FOB fell (F3.1): big explosion.</summary>
    [Signal] public delegate void FobDestroyedEventHandler(Vector3 position);

    /// <summary>The FOB's turret was destroyed (F3.1).</summary>
    [Signal] public delegate void FobTurretDestroyedEventHandler(Vector3 position);

    /// <summary>An emplacement was destroyed (F3.4): explosion.</summary>
    [Signal] public delegate void EmplacementDestroyedEventHandler(Vector3 position);

    private EventBus? _events;

    public int GibsRelayed { get; private set; }

    public override void _Ready()
    {
        if (!Bootstrap.Services.TryGet(out _events)) return;
        _events.Subscribe<CorpseGibbed>(OnGibbed);
        _events.Subscribe<EnemyKilled>(OnKilled);
        _events.Subscribe<Bulwark.Sim.Combat.MechDamaged>(OnMechDamaged);
        _events.Subscribe<Bulwark.Sim.Projectiles.EnemyProjectileImpact>(OnGlob);
        _events.Subscribe<Bulwark.Sim.Combat.PlayerDowned>(OnDowned);
        _events.Subscribe<Bulwark.Sim.Td.FobDamaged>(OnFobHit);
        _events.Subscribe<Bulwark.Sim.Td.FobDestroyed>(OnFobDestroyed);
        _events.Subscribe<Bulwark.Sim.Td.FobTurretDestroyed>(OnTurretDestroyed);
        _events.Subscribe<Bulwark.Sim.Td.EmplacementDestroyed>(OnEmplacementDestroyed);
    }

    public override void _ExitTree()
    {
        _events?.Unsubscribe<CorpseGibbed>(OnGibbed);
        _events?.Unsubscribe<EnemyKilled>(OnKilled);
        _events?.Unsubscribe<Bulwark.Sim.Combat.MechDamaged>(OnMechDamaged);
        _events?.Unsubscribe<Bulwark.Sim.Projectiles.EnemyProjectileImpact>(OnGlob);
        _events?.Unsubscribe<Bulwark.Sim.Combat.PlayerDowned>(OnDowned);
        _events?.Unsubscribe<Bulwark.Sim.Td.FobDamaged>(OnFobHit);
        _events?.Unsubscribe<Bulwark.Sim.Td.FobDestroyed>(OnFobDestroyed);
        _events?.Unsubscribe<Bulwark.Sim.Td.FobTurretDestroyed>(OnTurretDestroyed);
        _events?.Unsubscribe<Bulwark.Sim.Td.EmplacementDestroyed>(OnEmplacementDestroyed);
    }

    private void OnEmplacementDestroyed(in Bulwark.Sim.Td.EmplacementDestroyed e) => EmitSignal(SignalName.EmplacementDestroyed, e.Centre);

    private void OnFobHit(in Bulwark.Sim.Td.FobDamaged e) => EmitSignal(SignalName.FobHit, e.HitPoint, e.FromDirection, e.Amount);

    private void OnFobDestroyed(in Bulwark.Sim.Td.FobDestroyed e) => EmitSignal(SignalName.FobDestroyed, e.Position);

    private void OnTurretDestroyed(in Bulwark.Sim.Td.FobTurretDestroyed e) => EmitSignal(SignalName.FobTurretDestroyed, e.Position);

    private void OnDowned(in Bulwark.Sim.Combat.PlayerDowned e) => EmitSignal(SignalName.MechDowned, e.Position);

    private void OnGibbed(in CorpseGibbed e)
    {
        GibsRelayed++;
        EmitSignal(SignalName.CorpseGibbed, e.Position, e.Velocity);
    }

    private void OnKilled(in EnemyKilled e) => EmitSignal(SignalName.EnemyKilled, e.Position, e.Velocity);

    private void OnGlob(in Bulwark.Sim.Projectiles.EnemyProjectileImpact e) =>
        EmitSignal(SignalName.GlobImpact, e.Position, e.Normal, (int)e.Surface);

    private void OnMechDamaged(in Bulwark.Sim.Combat.MechDamaged e) =>
        EmitSignal(SignalName.MechHit, e.HitPoint, e.FromDirection, e.Amount);
}
