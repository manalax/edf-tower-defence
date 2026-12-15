namespace Bulwark.Sim.Squads;

using System;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Godot;

/// <summary>Buy an NPC squad of a type (F4.5). Host-validated: type, cap, points, an FOB to deploy at.</summary>
public struct BuySquadRequest : ICommand
{
    public ushort TypeIndex;

    public readonly void Serialize(NetWriter writer) => writer.WriteUShort(TypeIndex);

    public void Deserialize(ref NetReader reader) => TypeIndex = reader.ReadUShort();
}

/// <summary>An order for up to <see cref="MaxSquads"/> of the sender's squads (F4.5, GDD §5.4).</summary>
public struct SquadOrderCommand : ICommand
{
    public const int MaxSquads = 6;

    public byte Count;
    public int Id0, Id1, Id2, Id3, Id4, Id5;
    public SquadOrderKind Kind;
    public Vector3 Point;
    public float Radius;

    /// <summary>Follow: the mech's peer id. Guard: the emplacement/FOB aggro target id.</summary>
    public int TargetId;

    public readonly int IdAt(int i) => i switch { 0 => Id0, 1 => Id1, 2 => Id2, 3 => Id3, 4 => Id4, _ => Id5 };

    public void SetIds(ReadOnlySpan<int> ids)
    {
        Count = (byte)Math.Min(ids.Length, MaxSquads);
        for (int i = 0; i < Count; i++)
            switch (i)
            {
                case 0: Id0 = ids[i]; break;
                case 1: Id1 = ids[i]; break;
                case 2: Id2 = ids[i]; break;
                case 3: Id3 = ids[i]; break;
                case 4: Id4 = ids[i]; break;
                default: Id5 = ids[i]; break;
            }
    }

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteByte(Count);
        for (int i = 0; i < Count; i++) writer.WriteInt(IdAt(i));
        writer.WriteByte((byte)Kind);
        writer.WriteVector3(Point);
        writer.WriteFloat(Radius);
        writer.WriteInt(TargetId);
    }

    public void Deserialize(ref NetReader reader)
    {
        Count = reader.ReadByte();
        if (Count > MaxSquads) Count = MaxSquads + 1; // flagged invalid by the validator (rest unread → malformed)
        Span<int> ids = stackalloc int[MaxSquads];
        int n = Math.Min((int)Count, MaxSquads);
        for (int i = 0; i < n; i++) ids[i] = reader.ReadInt();
        byte c = Count;
        SetIds(ids[..n]);
        Count = c;
        Kind = (SquadOrderKind)reader.ReadByte();
        Point = reader.ReadVector3();
        Radius = reader.ReadFloat();
        TargetId = reader.ReadInt();
    }
}

public static class SquadCommands
{
    public const float MinHoldRadius = 4f, MaxHoldRadius = 40f;

    public static void Register(CommandDispatcher dispatcher, SquadSim sim)
    {
        dispatcher.AddValidator((in CommandContext _, in BuySquadRequest cmd) =>
            sim.CheckBuy(cmd.TypeIndex) is var r && r == RejectReason.None ? CommandResult.Ok : CommandResult.Reject(r));
        dispatcher.SetHandler((in CommandContext ctx, in BuySquadRequest cmd) => sim.Buy(cmd.TypeIndex, ctx.SenderPeer));

        dispatcher.AddValidator((in CommandContext ctx, in SquadOrderCommand cmd) =>
        {
            if (cmd.Count is 0 or > SquadOrderCommand.MaxSquads || (byte)cmd.Kind > (byte)SquadOrderKind.Retreat)
                return CommandResult.Reject(RejectReason.InvalidArgument);
            if (cmd.Kind == SquadOrderKind.HoldArea && cmd.Radius is < MinHoldRadius or > MaxHoldRadius)
                return CommandResult.Reject(RejectReason.InvalidArgument);
            if (!float.IsFinite(cmd.Point.X) || !float.IsFinite(cmd.Point.Z)) return CommandResult.Reject(RejectReason.InvalidArgument);
            for (int i = 0; i < cmd.Count; i++)
            {
                var r = sim.CheckOrder(cmd.IdAt(i), ctx.SenderPeer, cmd.Kind, cmd.TargetId);
                if (r != RejectReason.None) return CommandResult.Reject(r);
            }
            return CommandResult.Ok;
        });
        dispatcher.SetHandler((in CommandContext _, in SquadOrderCommand cmd) =>
        {
            for (int i = 0; i < cmd.Count; i++) sim.Order(cmd.IdAt(i), cmd.Kind, cmd.Point, cmd.Radius, cmd.TargetId);
        });
    }
}
