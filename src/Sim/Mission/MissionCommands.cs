namespace Bulwark.Sim.Mission;

using Bulwark.Net;
using Bulwark.Net.Commands;

/// <summary>The host is ready: ends Prep or the intermission now (F5.1). Host only.</summary>
public struct MissionReadyCommand : ICommand
{
    public readonly void Serialize(NetWriter writer) { }

    public void Deserialize(ref NetReader reader) { }
}

/// <summary>Debug mission control (F5.1, debug builds): 0 = skip the phase, 1 = force Victory.</summary>
public struct DebugMissionCommand : ICommand
{
    public byte Action;

    public readonly void Serialize(NetWriter writer) => writer.WriteByte(Action);

    public void Deserialize(ref NetReader reader) => Action = reader.ReadByte();
}

public static class MissionCommands
{
    public static void Register(CommandDispatcher dispatcher, MissionSim sim, bool debugBuild)
    {
        dispatcher.AddValidator((in CommandContext ctx, in MissionReadyCommand _) =>
            sim.CheckReady(ctx.SenderPeer) is var r && r == RejectReason.None ? CommandResult.Ok : CommandResult.Reject(r));
        dispatcher.SetHandler((in CommandContext _, in MissionReadyCommand _) => sim.Ready());

        dispatcher.AddValidator((in CommandContext _, in DebugMissionCommand cmd) =>
        {
            if (!debugBuild) return CommandResult.Reject(RejectReason.NotPermitted);
            if (cmd.Action > 1) return CommandResult.Reject(RejectReason.InvalidArgument);
            return sim.IsPlaying ? CommandResult.Ok : CommandResult.Reject(RejectReason.InvalidState);
        });
        dispatcher.SetHandler((in CommandContext _, in DebugMissionCommand cmd) =>
        {
            if (cmd.Action == 0) sim.SkipPhase();
            else sim.ForceVictory();
        });
    }
}
