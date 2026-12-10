namespace Bulwark.Net.Commands;

using System;
using Bulwark.Core;

/// <summary>
/// Host-side sim system that drains the transport at the start of each tick, so commands are
/// applied at tick boundaries and stamped with the tick they took effect on.
/// Register with a very low order so it runs before every gameplay system.
/// </summary>
public sealed class CommandPump : ISimTickable
{
    public const int TickOrder = -1000;

    private readonly INetTransport _transport;
    private readonly CommandDispatcher _dispatcher;

    public CommandPump(INetTransport transport, CommandDispatcher dispatcher)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public void SimTick(long tick, float dt)
    {
        _dispatcher.CurrentTick = tick;
        _transport.Poll(_dispatcher);
    }
}
