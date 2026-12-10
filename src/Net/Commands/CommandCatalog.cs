namespace Bulwark.Net.Commands;

using Bulwark.Mech.Commands;

/// <summary>
/// The single list of game commands and their stable wire ids. Host and clients both build their
/// registry from here, so ids always agree. Never renumber or reuse an id; append new ones.
/// <para>Id ranges: 1–999 gameplay commands; 60000–65535 reserved for tests and tools.</para>
/// </summary>
public static class CommandCatalog
{
    public const ushort FirstTestId = 60000;

    public static CommandRegistry CreateRegistry()
    {
        var registry = new CommandRegistry();
        registry.Register<PlayerInputCommand>(1);   // F1.1
        // Gameplay commands are added by the features that introduce them, e.g.:
        // registry.Register<BuildRequest>(10);   // F3.3
        return registry;
    }
}
