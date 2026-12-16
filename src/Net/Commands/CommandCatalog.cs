namespace Bulwark.Net.Commands;

using Bulwark.Mech.Commands;

/// <summary>
/// The single list of game commands and their stable wire ids. Host and clients both build their
/// registry from here, so ids always agree. Never renumber or reuse an id; append new ones.
/// <para>Id ranges: 1–899 gameplay commands; 900–999 debug-only commands (host rejects in release);
/// 60000–65535 reserved for tests and tools.</para>
/// </summary>
public static class CommandCatalog
{
    public const ushort FirstTestId = 60000;

    public static CommandRegistry CreateRegistry()
    {
        var registry = new CommandRegistry();
        registry.Register<PlayerInputCommand>(1);   // F1.1
        registry.Register<Bulwark.Sim.Td.BuildRequest>(10); // F3.3
        registry.Register<Bulwark.Sim.Td.UpgradeRequest>(11); // F3.4
        registry.Register<Bulwark.Sim.Td.SellRequest>(12); // F3.4
        registry.Register<Bulwark.Mech.Commands.HoldModeCommand>(13); // F4.2
        registry.Register<Bulwark.Sim.Squads.BuySquadRequest>(14); // F4.5
        registry.Register<Bulwark.Sim.Squads.SquadOrderCommand>(15); // F4.5
        registry.Register<Bulwark.Sim.Pings.PingRequest>(16); // F4.7
        registry.Register<Bulwark.Sim.Pings.PingRemoveRequest>(17); // F4.7
        registry.Register<Bulwark.Sim.Mission.MissionReadyCommand>(18); // F5.1
        registry.Register<Bulwark.Sim.Swarm.DebugSwarmCommand>(900); // F2.1, debug range 900–999
        registry.Register<Bulwark.Sim.Flow.DebugFlowWallCommand>(901); // F2.3
        registry.Register<Bulwark.Mech.Commands.DebugMechCommand>(902); // F2.9
        registry.Register<Bulwark.Sim.Td.DebugPointsCommand>(903); // F3.2
        registry.Register<Bulwark.Sim.Td.DebugRemoveStructureCommand>(904); // F3.3
        registry.Register<Bulwark.Sim.Mission.DebugMissionCommand>(905); // F5.1
        return registry;
    }
}
