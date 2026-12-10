namespace Bulwark.Net.Commands;

using System;

/// <summary>Wire message kinds (first byte of every packet). Append only.</summary>
public enum MessageKind : byte
{
    Invalid = 0,
    Command = 1,
}

/// <summary>
/// Client-side entry point for player intent: serialises a command and sends it to the host.
/// UI and input code call this; they never mutate sim state directly.
/// Packet layout: <c>[u8 MessageKind.Command][u16 commandId][payload]</c>.
/// </summary>
public sealed class CommandSender
{
    public const int HeaderSize = 3;

    private readonly INetTransport _transport;
    private readonly CommandRegistry _registry;
    private readonly NetWriter _writer = new();

    public CommandSender(INetTransport transport, CommandRegistry registry)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public void Send<T>(in T command) where T : struct, ICommand
    {
        _writer.Reset();
        WriteCommand(_writer, _registry.IdOf<T>(), command);
        _transport.Send(PeerIds.Host, _writer.WrittenSpan, NetChannel.Reliable);
    }

    /// <summary>Writes a full command packet (header + payload). Exposed for tests and tools.</summary>
    public static void WriteCommand<T>(NetWriter writer, ushort id, in T command) where T : struct, ICommand
    {
        writer.WriteByte((byte)MessageKind.Command);
        writer.WriteUShort(id);
        command.Serialize(writer);
    }
}
