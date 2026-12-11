namespace Bulwark.Sim.Swarm;

using System;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.World;

public enum DebugSwarmAction : byte
{
    SpawnBurst = 1,
    Clear = 2,
}

/// <summary>
/// Debug-only swarm control (F2.1 sandbox keys). Goes through the command pipeline like all intent
/// (CLAUDE.md: input never mutates the sim); the host rejects it in non-debug builds.
/// </summary>
public struct DebugSwarmCommand : ICommand
{
    public DebugSwarmAction Action;
    public ushort Count;

    /// <summary>Which enemy to spawn (index into the registered kinds: 0 = Skitter, 1 = Spitter; F2.7).</summary>
    public byte Kind;

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteByte((byte)Action);
        writer.WriteUShort(Count);
        writer.WriteByte(Kind);
    }

    public void Deserialize(ref NetReader reader)
    {
        Action = (DebugSwarmAction)reader.ReadByte();
        Count = reader.ReadUShort();
        Kind = reader.ReadByte();
    }
}

/// <summary>Host-side validation and handling of swarm debug commands.</summary>
public static class SwarmCommands
{
    public const int MaxBurst = 1000;
    public const float BurstScatter = 12f;

    /// <param name="debugBuild">Whether debug commands are allowed (OS.IsDebugBuild() in the game).</param>
    /// <param name="spawnType">Enemy type the debug burst spawns.</param>
    public static void Register(CommandDispatcher dispatcher, EnemySim enemies, SimWorld world, bool debugBuild, byte spawnType) =>
        Register(dispatcher, enemies, world, debugBuild, new[] { spawnType });

    /// <param name="kindTypes">Enemy type id for each debug kind (index = <see cref="DebugSwarmCommand.Kind"/>).</param>
    public static void Register(CommandDispatcher dispatcher, EnemySim enemies, SimWorld world, bool debugBuild, byte[] kindTypes)
    {
        dispatcher.AddValidator((in CommandContext ctx, in DebugSwarmCommand cmd) =>
        {
            if (!debugBuild) return CommandResult.Reject(RejectReason.NotPermitted);
            if (ctx.SenderPeer != PeerIds.Host) return CommandResult.Reject(RejectReason.NotPermitted);
            return cmd.Action switch
            {
                DebugSwarmAction.SpawnBurst when cmd.Kind >= kindTypes.Length => CommandResult.Reject(RejectReason.InvalidArgument),
                DebugSwarmAction.SpawnBurst when cmd.Count is > 0 and <= MaxBurst && world.SpawnPoints.Length > 0 => CommandResult.Ok,
                DebugSwarmAction.SpawnBurst when world.SpawnPoints.Length == 0 => CommandResult.Reject(RejectReason.InvalidState),
                DebugSwarmAction.Clear => CommandResult.Ok,
                _ => CommandResult.Reject(RejectReason.InvalidArgument),
            };
        });
        dispatcher.SetHandler((in CommandContext _, in DebugSwarmCommand cmd) =>
        {
            if (cmd.Action == DebugSwarmAction.Clear) enemies.Clear();
            else enemies.SpawnBurst(kindTypes[cmd.Kind], world.SpawnPoints[0], cmd.Count, BurstScatter);
        });
    }
}
