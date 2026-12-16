namespace Bulwark.Sim.Pings;

using Bulwark.Net;
using Bulwark.Net.Commands;
using Godot;

/// <summary>Place a ping (F4.7). Any player may ping (GDD §5.1). Host checks type, bounds and the rate limit.</summary>
public struct PingRequest : ICommand
{
    public PingType Type;
    public Vector3 Point;
    /// <summary>The pinged enemy (0 = none); a dead or unknown id places the ping unattached.</summary>
    public ushort EnemyNetId;

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteByte((byte)Type);
        writer.WriteVector3(Point);
        writer.WriteUShort(EnemyNetId);
    }

    public void Deserialize(ref NetReader reader)
    {
        Type = (PingType)reader.ReadByte();
        Point = reader.ReadVector3();
        EnemyNetId = reader.ReadUShort();
    }
}

/// <summary>Remove one of the sender's own pings (F4.7).</summary>
public struct PingRemoveRequest : ICommand
{
    public int PingId;

    public readonly void Serialize(NetWriter writer) => writer.WriteInt(PingId);

    public void Deserialize(ref NetReader reader) => PingId = reader.ReadInt();
}

public static class PingCommands
{
    public static void Register(CommandDispatcher dispatcher, PingSim sim)
    {
        dispatcher.AddValidator((in CommandContext ctx, in PingRequest cmd) =>
            sim.CheckPlace(ctx.SenderPeer, cmd.Type, cmd.Point) is var r && r == RejectReason.None ? CommandResult.Ok : CommandResult.Reject(r));
        dispatcher.SetHandler((in CommandContext ctx, in PingRequest cmd) => sim.Place(ctx.SenderPeer, cmd.Type, cmd.Point, cmd.EnemyNetId));

        dispatcher.AddValidator((in CommandContext ctx, in PingRemoveRequest cmd) =>
            sim.CheckRemove(cmd.PingId, ctx.SenderPeer) is var r && r == RejectReason.None ? CommandResult.Ok : CommandResult.Reject(r));
        dispatcher.SetHandler((in CommandContext _, in PingRemoveRequest cmd) => sim.Remove(cmd.PingId));
    }
}
