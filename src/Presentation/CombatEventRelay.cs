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

    private EventBus? _events;

    public int GibsRelayed { get; private set; }

    public override void _Ready()
    {
        if (!Bootstrap.Services.TryGet(out _events)) return;
        _events.Subscribe<CorpseGibbed>(OnGibbed);
        _events.Subscribe<EnemyKilled>(OnKilled);
    }

    public override void _ExitTree()
    {
        _events?.Unsubscribe<CorpseGibbed>(OnGibbed);
        _events?.Unsubscribe<EnemyKilled>(OnKilled);
    }

    private void OnGibbed(in CorpseGibbed e)
    {
        GibsRelayed++;
        EmitSignal(SignalName.CorpseGibbed, e.Position, e.Velocity);
    }

    private void OnKilled(in EnemyKilled e) => EmitSignal(SignalName.EnemyKilled, e.Position, e.Velocity);
}
