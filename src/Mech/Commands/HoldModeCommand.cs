namespace Bulwark.Mech.Commands;

using Bulwark.Net;
using Bulwark.Net.Commands;

/// <summary>The pilot entered (On = 1) or left (On = 0) Command View: their mech holds and auto-defends (F4.2).</summary>
public struct HoldModeCommand : ICommand
{
    public byte On;

    public readonly void Serialize(NetWriter writer) => writer.WriteByte(On);

    public void Deserialize(ref NetReader reader) => On = reader.ReadByte();
}

/// <summary>A mech that can enter Hold mode.</summary>
public interface IHoldable
{
    bool HoldMode { get; }

    void SetHoldMode(bool on);
}

public static class HoldCommands
{
    public static void Register(CommandDispatcher dispatcher, MechRegistry mechs)
    {
        dispatcher.AddValidator((in CommandContext ctx, in HoldModeCommand cmd) =>
        {
            if (cmd.On > 1) return CommandResult.Reject(RejectReason.InvalidArgument);
            return mechs.TryGet(ctx.SenderPeer, out var m) && m is IHoldable ? CommandResult.Ok : CommandResult.Reject(RejectReason.InvalidState);
        });
        dispatcher.SetHandler((in CommandContext ctx, in HoldModeCommand cmd) =>
        {
            if (mechs.TryGet(ctx.SenderPeer, out var m) && m is IHoldable h) h.SetHoldMode(cmd.On != 0);
        });
    }
}
