namespace Bulwark.Mech.Commands;

using System;
using Bulwark.Net.Commands;
using Godot;

/// <summary>Host-side validation and handling of mech commands.</summary>
public static class MechCommands
{
    /// <summary>Slack for float rounding when checking client-clamped values.</summary>
    private const float Slack = 0.01f;

    private const MechButtons KnownButtons = MechButtons.Jump | MechButtons.Boost | MechButtons.QuickBoost;

    public static void Register(CommandDispatcher dispatcher, MechRegistry mechs)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(mechs);

        dispatcher.AddValidator((in CommandContext ctx, in PlayerInputCommand cmd) => Validate(mechs, ctx, cmd));
        dispatcher.SetHandler((in CommandContext ctx, in PlayerInputCommand cmd) =>
        {
            mechs.TryGet(ctx.SenderPeer, out var mech);
            var intent = new MechIntent
            {
                Move = new Vector2(cmd.MoveX, cmd.MoveForward),
                AimYaw = MechMotor.WrapAngle(cmd.AimYaw),
                AimPitch = cmd.AimPitch,
                Jump = (cmd.Buttons & MechButtons.Jump) != 0,
                Boost = (cmd.Buttons & MechButtons.Boost) != 0,
                QuickBoost = (cmd.Buttons & MechButtons.QuickBoost) != 0,
            };
            mech.SetIntent(intent);
        });
    }

    public static CommandResult Validate(MechRegistry mechs, in CommandContext ctx, in PlayerInputCommand cmd)
    {
        if (!float.IsFinite(cmd.MoveX) || !float.IsFinite(cmd.MoveForward) ||
            !float.IsFinite(cmd.AimYaw) || !float.IsFinite(cmd.AimPitch))
            return CommandResult.Reject(RejectReason.InvalidArgument);
        if (cmd.MoveX * cmd.MoveX + cmd.MoveForward * cmd.MoveForward > (1f + Slack) * (1f + Slack))
            return CommandResult.Reject(RejectReason.InvalidArgument);
        if ((cmd.Buttons & ~KnownButtons) != 0)
            return CommandResult.Reject(RejectReason.InvalidArgument);
        if (!mechs.TryGet(ctx.SenderPeer, out var mech))
            return CommandResult.Reject(RejectReason.InvalidState);
        if (MathF.Abs(cmd.AimPitch) > mech.Stats.PitchLimit + Slack)
            return CommandResult.Reject(RejectReason.InvalidArgument);
        return CommandResult.Ok;
    }
}
