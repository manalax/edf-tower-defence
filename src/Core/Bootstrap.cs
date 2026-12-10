namespace Bulwark.Core;

using Bulwark.Net;
using Bulwark.Net.Commands;
using Godot;

/// <summary>
/// Autoload (registered as "Bootstrap" in project.godot) and composition root. Creates the core
/// services before any scene loads and drives the fixed-step <see cref="GameClock"/> once per frame.
/// Kept deliberately thin: logic lives in pure C# services so it can be unit-tested.
/// </summary>
public partial class Bootstrap : Node
{
    /// <summary>Global service registry. Valid after the autoload has entered the tree.</summary>
    public static ServiceLocator Services { get; private set; } = new();

    public GameClock Clock { get; private set; } = null!;
    public EventBus Events { get; private set; } = null!;

    public override void _EnterTree()
    {
        Services = new ServiceLocator();
        Clock = new GameClock();
        Events = new EventBus();
        Services.Register(Clock);
        Services.Register(Events);

        // Single player = host with zero remote clients over a loopback transport (ARCHITECTURE §3).
        // M6 swaps the transport for ENet/Steam; everything else stays the same.
        INetTransport transport = new LoopbackTransport();
        var registry = CommandCatalog.CreateRegistry();
        var dispatcher = new CommandDispatcher(registry, Events);
        Services.Register(transport);
        Services.Register(registry);
        Services.Register(dispatcher);
        Services.Register(new CommandSender(transport, registry));
        Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);

        // Run before every other node's _Process so presentation reads this frame's sim state and Alpha.
        // Default (pausable) process mode: pausing the SceneTree also pauses the sim.
        ProcessPriority = int.MinValue;
    }

    public override void _Process(double delta) => Clock.Advance(delta);

    // GDScript-facing accessors (UI/debug glue reads these through the autoload).
    public long GetSimTick() => Clock.Tick;
    public float GetSimAlpha() => Clock.Alpha;
}
