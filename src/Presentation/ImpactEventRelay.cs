namespace Bulwark.Presentation;

using Bulwark.Core;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>
/// Bridges the C# <see cref="EventBus"/> to GDScript: re-emits <see cref="ProjectileImpact"/> as a Godot
/// signal so VFX glue (GDScript, CLAUDE.md) can react without depending on C# struct types.
/// </summary>
public partial class ImpactEventRelay : Node
{
    /// <param name="surface">0 = terrain, 1 = static prop (<see cref="ImpactSurface"/>).</param>
    [Signal]
    public delegate void ImpactEventHandler(Vector3 position, Vector3 normal, int surface, int visualId);

    private EventBus? _events;

    public long Relayed { get; private set; }

    public override void _Ready()
    {
        if (Bootstrap.Services.TryGet(out _events))
            _events.Subscribe<ProjectileImpact>(OnImpact);
    }

    public override void _ExitTree() => _events?.Unsubscribe<ProjectileImpact>(OnImpact);

    private void OnImpact(in ProjectileImpact e)
    {
        Relayed++;
        EmitSignal(SignalName.Impact, e.Position, e.Normal, (int)e.Surface, (int)e.VisualId);
    }
}
