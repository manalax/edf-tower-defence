namespace Bulwark.Sim.Flow;

using System;
using System.Collections.Generic;
using Bulwark.Net;
using Bulwark.Net.Commands;

/// <summary>
/// Debug-only toggle of a test blocker wall across the greybox's main route (F2.3, sandbox key F8), so the
/// worker-thread recompute and swap can be seen before barricades exist (F3.4). Host rejects it in
/// non-debug builds, like <c>DebugSwarmCommand</c>.
/// </summary>
public struct DebugFlowWallCommand : ICommand
{
    public byte Toggle;

    public readonly void Serialize(NetWriter writer) => writer.WriteByte(Toggle);

    public void Deserialize(ref NetReader reader) => Toggle = reader.ReadByte();
}

public static class FlowCommands
{
    /// <summary>Blocker id of the debug wall (emplacements use positive ids).</summary>
    public const int DebugWallId = -1;

    /// <summary>The wall: one cell thick at z = <see cref="WallZ"/>, x ∈ [−<see cref="WallHalfWidth"/>, +].</summary>
    public const float WallZ = -50f;
    public const float WallHalfWidth = 20f;

    public static void Register(CommandDispatcher dispatcher, FlowFieldService flow, bool debugBuild)
    {
        dispatcher.AddValidator((in CommandContext ctx, in DebugFlowWallCommand cmd) =>
        {
            if (!debugBuild || ctx.SenderPeer != PeerIds.Host) return CommandResult.Reject(RejectReason.NotPermitted);
            if (cmd.Toggle != 1) return CommandResult.Reject(RejectReason.InvalidArgument);
            return flow.Cost is null ? CommandResult.Reject(RejectReason.InvalidState) : CommandResult.Ok;
        });
        dispatcher.SetHandler((in CommandContext _, in DebugFlowWallCommand _) => ToggleWall(flow));
    }

    /// <returns>True if the wall is now up.</returns>
    public static bool ToggleWall(FlowFieldService flow)
    {
        if (flow.RemoveBlocker(DebugWallId)) return false;
        flow.SetBlocker(DebugWallId, WallCells(flow.Cost!.Grid));
        return true;
    }

    public static int[] WallCells(FlowGrid grid)
    {
        var cells = new List<int>();
        int j = grid.RowOf(WallZ);
        for (int i = grid.ColumnOf(-WallHalfWidth); i <= grid.ColumnOf(WallHalfWidth); i++) cells.Add(grid.Index(i, j));
        return cells.ToArray();
    }
}
