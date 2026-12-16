namespace Bulwark.Net.Commands;

/// <summary>
/// A unit of player intent (ARCHITECTURE §3 rule 1): <c>PlayerInputCommand</c>, <c>BuildRequest</c>, …
/// Commands are structs so the host can decode and dispatch them without allocating.
/// <see cref="Deserialize"/> must read exactly what <see cref="Serialize"/> wrote.
/// </summary>
public interface ICommand
{
    void Serialize(NetWriter writer);

    void Deserialize(ref NetReader reader);
}

/// <summary>Why the host refused a command. Sent back to clients in M6, so values are stable: append only.</summary>
public enum RejectReason : byte
{
    None = 0,
    Malformed = 1,
    UnknownCommand = 2,
    NoHandler = 3,
    NotPermitted = 4,
    NotOwner = 5,
    InsufficientPoints = 6,
    InvalidPlacement = 7,
    InvalidTarget = 8,
    InvalidState = 9,
    InvalidArgument = 10,
    RateLimited = 11,
}

/// <summary>Outcome of a validation hook.</summary>
public readonly record struct CommandResult(RejectReason Reason)
{
    public static readonly CommandResult Ok = new(RejectReason.None);

    public bool IsOk => Reason == RejectReason.None;

    public static CommandResult Reject(RejectReason reason) => new(reason);
}

/// <summary>Who sent a command and when the host processed it.</summary>
public readonly record struct CommandContext(int SenderPeer, ushort CommandId, long Tick);

public delegate CommandResult CommandValidator<T>(in CommandContext context, in T command) where T : struct, ICommand;

public delegate void CommandHandler<T>(in CommandContext context, in T command) where T : struct, ICommand;

/// <summary>Runs for every command before its type-specific validators (e.g. privilege checks, F4.4).</summary>
public delegate CommandResult GlobalCommandValidator(in CommandContext context);
