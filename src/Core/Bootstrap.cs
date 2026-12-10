namespace Bulwark.Core;

using Godot;

/// <summary>
/// Autoload (registered as "Bootstrap" in project.godot). Creates the core services before any
/// scene loads and drives the fixed-step <see cref="GameClock"/> once per rendered frame.
/// Kept deliberately thin: logic lives in the pure C# services so it can be unit-tested.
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

        // Run before every other node's _Process so presentation reads this frame's sim state and Alpha.
        // Default (pausable) process mode: pausing the SceneTree also pauses the sim.
        ProcessPriority = int.MinValue;
    }

    public override void _Process(double delta) => Clock.Advance(delta);

    // GDScript-facing accessors (UI/debug glue reads these through the autoload).
    public long GetSimTick() => Clock.Tick;
    public float GetSimAlpha() => Clock.Alpha;
}
