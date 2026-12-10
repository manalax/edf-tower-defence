namespace Bulwark.Net.Commands;

using System;
using System.Collections.Generic;
using Bulwark.Core;

/// <summary>Published on the <see cref="EventBus"/> when the host refuses a command.</summary>
public readonly record struct CommandRejected(int SenderPeer, ushort CommandId, RejectReason Reason, long Tick);

/// <summary>
/// Host-side command intake (ARCHITECTURE §3 rule 2). For each packet it:
/// <list type="number">
/// <item>reads the header and rejects unknown command ids;</item>
/// <item>deserialises the payload, rejecting truncated packets or packets with trailing bytes;</item>
/// <item>runs global validators (privileges, …), then the command's own validators, stopping at the first rejection;</item>
/// <item>calls the command's single handler, which mutates the sim.</item>
/// </list>
/// Rejections never throw: they are counted and published as <see cref="CommandRejected"/>.
/// Exceptions thrown by validators or handlers are bugs and propagate.
/// Dispatching does not allocate.
/// </summary>
public sealed class CommandDispatcher : IPacketReceiver
{
    private readonly CommandRegistry _registry;
    private readonly EventBus? _events;
    private readonly Dictionary<ushort, Slot> _slots = new();
    private GlobalCommandValidator[] _globalValidators = Array.Empty<GlobalCommandValidator>();

    public CommandDispatcher(CommandRegistry registry, EventBus? events = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _events = events;
    }

    /// <summary>Sim tick stamped into <see cref="CommandContext.Tick"/>. Set by <see cref="CommandPump"/>.</summary>
    public long CurrentTick { get; set; }

    public long AcceptedCount { get; private set; }

    public long RejectedCount { get; private set; }

    public RejectReason LastRejectReason { get; private set; }

    public void AddGlobalValidator(GlobalCommandValidator validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        _globalValidators = Append(_globalValidators, validator);
    }

    public void AddValidator<T>(CommandValidator<T> validator) where T : struct, ICommand
    {
        ArgumentNullException.ThrowIfNull(validator);
        GetSlot<T>().AddValidator(validator);
    }

    /// <summary>Sets the single handler for <typeparamref name="T"/>. A command has exactly one owner system.</summary>
    public void SetHandler<T>(CommandHandler<T> handler) where T : struct, ICommand
    {
        ArgumentNullException.ThrowIfNull(handler);
        GetSlot<T>().SetHandler(handler);
    }

    public void OnPacket(int fromPeer, ReadOnlySpan<byte> data, NetChannel channel)
    {
        var reader = new NetReader(data);
        ushort id = 0;
        try
        {
            if ((MessageKind)reader.ReadByte() != MessageKind.Command)
            {
                Reject(fromPeer, 0, RejectReason.Malformed);
                return;
            }
            id = reader.ReadUShort();
        }
        catch (NetReadException)
        {
            Reject(fromPeer, id, RejectReason.Malformed);
            return;
        }

        if (!_registry.IsRegistered(id))
        {
            Reject(fromPeer, id, RejectReason.UnknownCommand);
            return;
        }
        if (!_slots.TryGetValue(id, out var slot) || !slot.HasHandler)
        {
            Reject(fromPeer, id, RejectReason.NoHandler);
            return;
        }

        var context = new CommandContext(fromPeer, id, CurrentTick);
        var reason = slot.Dispatch(ref reader, in context, _globalValidators);
        if (reason == RejectReason.None) AcceptedCount++;
        else Reject(fromPeer, id, reason);
    }

    private void Reject(int fromPeer, ushort id, RejectReason reason)
    {
        RejectedCount++;
        LastRejectReason = reason;
        _events?.Publish(new CommandRejected(fromPeer, id, reason, CurrentTick));
    }

    private Slot<T> GetSlot<T>() where T : struct, ICommand
    {
        ushort id = _registry.IdOf<T>();
        if (!_slots.TryGetValue(id, out var slot))
        {
            slot = new Slot<T>();
            _slots.Add(id, slot);
        }
        return (Slot<T>)slot;
    }

    private static TItem[] Append<TItem>(TItem[] array, TItem item)
    {
        var next = new TItem[array.Length + 1];
        array.CopyTo(next, 0);
        next[^1] = item;
        return next;
    }

    private abstract class Slot
    {
        public abstract bool HasHandler { get; }

        public abstract RejectReason Dispatch(ref NetReader reader, in CommandContext context, GlobalCommandValidator[] globals);
    }

    private sealed class Slot<T> : Slot where T : struct, ICommand
    {
        private CommandValidator<T>[] _validators = Array.Empty<CommandValidator<T>>();
        private CommandHandler<T>? _handler;

        public override bool HasHandler => _handler is not null;

        public void AddValidator(CommandValidator<T> validator) => _validators = Append(_validators, validator);

        public void SetHandler(CommandHandler<T> handler)
        {
            if (_handler is not null)
                throw new InvalidOperationException($"Command {typeof(T).Name} already has a handler.");
            _handler = handler;
        }

        public override RejectReason Dispatch(ref NetReader reader, in CommandContext context, GlobalCommandValidator[] globals)
        {
            T command = default;
            try
            {
                command.Deserialize(ref reader);
            }
            catch (NetReadException)
            {
                return RejectReason.Malformed;
            }
            if (reader.Remaining != 0) return RejectReason.Malformed;

            for (int i = 0; i < globals.Length; i++)
            {
                var result = globals[i](in context);
                if (!result.IsOk) return result.Reason;
            }
            for (int i = 0; i < _validators.Length; i++)
            {
                var result = _validators[i](in context, in command);
                if (!result.IsOk) return result.Reason;
            }

            _handler!(in context, in command);
            return RejectReason.None;
        }
    }
}
