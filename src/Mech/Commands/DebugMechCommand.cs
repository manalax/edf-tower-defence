namespace Bulwark.Mech.Commands;

using Bulwark.Net;
using Bulwark.Net.Commands;

public enum DebugMechAction : byte
{
    /// <summary>AP to 0: the sender's mech goes Downed.</summary>
    Down = 1,

    /// <summary>Full AP; a Downed mech stands back up.</summary>
    Repair = 2,
}

/// <summary>
/// Debug-only mech control (F2.9 sandbox keys F10/F11). Acts on the sender's own mech; the host rejects it in
/// release builds.
/// </summary>
public struct DebugMechCommand : ICommand
{
    public DebugMechAction Action;

    public readonly void Serialize(NetWriter writer) => writer.WriteByte((byte)Action);

    public void Deserialize(ref NetReader reader) => Action = (DebugMechAction)reader.ReadByte();
}

/// <summary>A mech the debug command can down or repair.</summary>
public interface IDebugRepairable
{
    void DebugDown();

    void DebugRepair();
}

public static class DebugMechCommands
{
    public static void Register(CommandDispatcher dispatcher, MechRegistry mechs, bool debugBuild)
    {
        dispatcher.AddValidator((in CommandContext ctx, in DebugMechCommand cmd) =>
        {
            if (!debugBuild) return CommandResult.Reject(RejectReason.NotPermitted);
            if (cmd.Action is not (DebugMechAction.Down or DebugMechAction.Repair)) return CommandResult.Reject(RejectReason.InvalidArgument);
            return mechs.TryGet(ctx.SenderPeer, out var m) && m is IDebugRepairable
                ? CommandResult.Ok
                : CommandResult.Reject(RejectReason.InvalidState);
        });
        dispatcher.SetHandler((in CommandContext ctx, in DebugMechCommand cmd) =>
        {
            if (!mechs.TryGet(ctx.SenderPeer, out var m) || m is not IDebugRepairable r) return;
            if (cmd.Action == DebugMechAction.Down) r.DebugDown();
            else r.DebugRepair();
        });
    }
}
