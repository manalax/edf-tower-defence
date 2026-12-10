namespace Bulwark.Tests.Net;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F0.3 AC: a dummy command goes sender → loopback → host dispatcher, is validated and handled.</summary>
[TestSuite]
public class CommandPipelineTest
{
    private const ushort DummyId = CommandCatalog.FirstTestId;
    private const ushort OtherId = CommandCatalog.FirstTestId + 1;

    private struct DummyCommand : ICommand
    {
        public int Amount;
        public Vector3 Position;
        public string DefId;

        public readonly void Serialize(NetWriter writer)
        {
            writer.WriteInt(Amount);
            writer.WriteVector3(Position);
            writer.WriteString(DefId ?? "");
        }

        public void Deserialize(ref NetReader reader)
        {
            Amount = reader.ReadInt();
            Position = reader.ReadVector3();
            DefId = reader.ReadString();
        }
    }

    private struct OtherCommand : ICommand
    {
        public byte Value;

        public readonly void Serialize(NetWriter writer) => writer.WriteByte(Value);

        public void Deserialize(ref NetReader reader) => Value = reader.ReadByte();
    }

    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly LoopbackTransport Transport = new();
        public readonly CommandRegistry Registry = new();
        public readonly CommandDispatcher Dispatcher;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejections = new();

        public Rig()
        {
            Registry.Register<DummyCommand>(DummyId);
            Registry.Register<OtherCommand>(OtherId);
            Dispatcher = new CommandDispatcher(Registry, Events);
            Sender = new CommandSender(Transport, Registry);
            Clock.Register(new CommandPump(Transport, Dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejections.Add(e));
        }

        public void RunOneTick() => Clock.Advance(Clock.TickDelta);

        public void SendRaw(params byte[] bytes) => Transport.Send(PeerIds.Host, bytes, NetChannel.Reliable);
    }

    [TestCase]
    public void DummyCommandIsReceivedAndValidatedByHost()
    {
        var rig = new Rig();
        var validated = new List<DummyCommand>();
        var handled = new List<(CommandContext Ctx, DummyCommand Cmd)>();
        rig.Dispatcher.AddValidator((in CommandContext _, in DummyCommand c) =>
        {
            validated.Add(c);
            return c.Amount > 0 ? CommandResult.Ok : CommandResult.Reject(RejectReason.InvalidArgument);
        });
        rig.Dispatcher.SetHandler((in CommandContext ctx, in DummyCommand c) => handled.Add((ctx, c)));

        rig.Sender.Send(new DummyCommand { Amount = 5, Position = new Vector3(1, 2, 3), DefId = "emplacement.autocannon" });
        AssertThat(handled.Count).IsEqual(0); // nothing applied until the host's next tick

        rig.RunOneTick();

        AssertThat(validated.Count).IsEqual(1);
        AssertThat(handled.Count).IsEqual(1);
        var (ctx, cmd) = handled[0];
        AssertThat(cmd.Amount).IsEqual(5);
        AssertThat(cmd.Position).IsEqual(new Vector3(1, 2, 3));
        AssertThat(cmd.DefId).IsEqual("emplacement.autocannon");
        AssertThat(ctx.SenderPeer).IsEqual(PeerIds.Host);
        AssertThat(ctx.CommandId).IsEqual(DummyId);
        AssertThat(ctx.Tick).IsEqual(1L);
        AssertThat(rig.Dispatcher.AcceptedCount).IsEqual(1L);
        AssertThat(rig.Rejections.Count).IsEqual(0);
    }

    [TestCase]
    public void FailedValidationBlocksHandlerAndPublishesRejection()
    {
        var rig = new Rig();
        int handled = 0;
        rig.Dispatcher.AddValidator((in CommandContext _, in DummyCommand c) =>
            c.Amount > 0 ? CommandResult.Ok : CommandResult.Reject(RejectReason.InsufficientPoints));
        rig.Dispatcher.SetHandler((in CommandContext _, in DummyCommand _) => handled++);

        rig.Sender.Send(new DummyCommand { Amount = -1, DefId = "x" });
        rig.RunOneTick();

        AssertThat(handled).IsEqual(0);
        AssertThat(rig.Dispatcher.RejectedCount).IsEqual(1L);
        AssertThat(rig.Rejections.Count).IsEqual(1);
        AssertThat(rig.Rejections[0].Reason).IsEqual(RejectReason.InsufficientPoints);
        AssertThat(rig.Rejections[0].CommandId).IsEqual(DummyId);
        AssertThat(rig.Rejections[0].SenderPeer).IsEqual(PeerIds.Host);
        AssertThat(rig.Rejections[0].Tick).IsEqual(1L);
    }

    [TestCase]
    public void ValidatorsRunGlobalFirstThenInOrderAndStopAtFirstRejection()
    {
        var rig = new Rig();
        var log = new List<string>();
        rig.Dispatcher.AddGlobalValidator((in CommandContext _) =>
        {
            log.Add("global");
            return CommandResult.Ok;
        });
        rig.Dispatcher.AddValidator((in CommandContext _, in DummyCommand _) =>
        {
            log.Add("v1");
            return CommandResult.Reject(RejectReason.NotOwner);
        });
        rig.Dispatcher.AddValidator((in CommandContext _, in DummyCommand _) =>
        {
            log.Add("v2");
            return CommandResult.Ok;
        });
        rig.Dispatcher.SetHandler((in CommandContext _, in DummyCommand _) => log.Add("handler"));

        rig.Sender.Send(new DummyCommand { DefId = "x" });
        rig.RunOneTick();

        AssertThat(log).ContainsExactly("global", "v1");
        AssertThat(rig.Rejections[0].Reason).IsEqual(RejectReason.NotOwner);
    }

    [TestCase]
    public void GlobalValidatorCanRejectAnyCommand()
    {
        var rig = new Rig();
        int handled = 0;
        rig.Dispatcher.AddGlobalValidator((in CommandContext _) => CommandResult.Reject(RejectReason.NotPermitted));
        rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand _) => handled++);

        rig.Sender.Send(new OtherCommand { Value = 1 });
        rig.RunOneTick();

        AssertThat(handled).IsEqual(0);
        AssertThat(rig.Rejections[0].Reason).IsEqual(RejectReason.NotPermitted);
    }

    [TestCase]
    public void CommandsAreRoutedByType()
    {
        var rig = new Rig();
        var log = new List<string>();
        rig.Dispatcher.SetHandler((in CommandContext _, in DummyCommand c) => log.Add($"dummy:{c.Amount}"));
        rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand c) => log.Add($"other:{c.Value}"));

        rig.Sender.Send(new OtherCommand { Value = 3 });
        rig.Sender.Send(new DummyCommand { Amount = 4, DefId = "x" });
        rig.Sender.Send(new OtherCommand { Value = 5 });
        rig.RunOneTick();

        AssertThat(log).ContainsExactly("other:3", "dummy:4", "other:5");
    }

    [TestCase]
    public void UnknownCommandIdIsRejected()
    {
        var rig = new Rig();
        rig.SendRaw((byte)MessageKind.Command, 0x39, 0x05); // id 1337, not registered
        rig.RunOneTick();
        AssertThat(rig.Rejections[0].Reason).IsEqual(RejectReason.UnknownCommand);
        AssertThat(rig.Rejections[0].CommandId).IsEqual((ushort)1337);
    }

    [TestCase]
    public void RegisteredCommandWithoutHandlerIsRejected()
    {
        var rig = new Rig();
        rig.Sender.Send(new OtherCommand { Value = 1 });
        rig.RunOneTick();
        AssertThat(rig.Rejections[0].Reason).IsEqual(RejectReason.NoHandler);
    }

    [TestCase]
    public void MalformedPacketsAreRejectedNotThrown()
    {
        var rig = new Rig();
        int handled = 0;
        rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand _) => handled++);
        var otherId = BitConverter.GetBytes(OtherId); // little-endian on all supported platforms

        rig.SendRaw();                                                     // empty
        rig.SendRaw((byte)MessageKind.Command, otherId[0]);                // truncated header
        rig.SendRaw((byte)MessageKind.Command, otherId[0], otherId[1]);    // missing payload
        rig.SendRaw((byte)MessageKind.Command, otherId[0], otherId[1], 1, 99); // trailing byte
        rig.SendRaw(42, otherId[0], otherId[1], 1);                        // wrong message kind
        rig.RunOneTick();

        AssertThat(handled).IsEqual(0);
        AssertThat(rig.Rejections.Count).IsEqual(5);
        foreach (var r in rig.Rejections)
            AssertThat(r.Reason).IsEqual(RejectReason.Malformed);
    }

    [TestCase]
    public void CommandsApplyOnTheTickAfterTheyAreSent()
    {
        var rig = new Rig();
        var ticks = new List<long>();
        rig.Dispatcher.SetHandler((in CommandContext ctx, in OtherCommand _) => ticks.Add(ctx.Tick));
        rig.Sender.Send(new OtherCommand());
        rig.RunOneTick();
        rig.RunOneTick();
        rig.Sender.Send(new OtherCommand());
        rig.RunOneTick();
        AssertThat(ticks).ContainsExactly(1L, 3L);
    }

    [TestCase]
    public void SecondHandlerForSameCommandThrows()
    {
        var rig = new Rig();
        rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand _) => { });
        AssertThrown(() => rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand _) => { }))
            .IsInstanceOf<InvalidOperationException>();
    }

    [TestCase]
    public void RegistryRejectsDuplicatesAndReservedId()
    {
        var registry = new CommandRegistry();
        registry.Register<OtherCommand>(5);
        AssertThrown(() => registry.Register<DummyCommand>(5)).IsInstanceOf<InvalidOperationException>();
        AssertThrown(() => registry.Register<OtherCommand>(6)).IsInstanceOf<InvalidOperationException>();
        AssertThrown(() => registry.Register<DummyCommand>(0)).IsInstanceOf<ArgumentOutOfRangeException>();
        AssertThrown(() => new CommandSender(new LoopbackTransport(), registry).Send(new DummyCommand()))
            .IsInstanceOf<InvalidOperationException>();
    }

    [TestCase]
    public void SteadyStateSendAndDispatchDoNotAllocate()
    {
        var rig = new Rig();
        long sum = 0;
        rig.Dispatcher.AddValidator((in CommandContext _, in OtherCommand _) => CommandResult.Ok);
        rig.Dispatcher.SetHandler((in CommandContext _, in OtherCommand c) => sum += c.Value);
        for (int i = 0; i < 4; i++) // warm up: JIT, arena growth
        {
            rig.Sender.Send(new OtherCommand { Value = 1 });
            rig.RunOneTick();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            rig.Sender.Send(new OtherCommand { Value = 1 });
            rig.Sender.Send(new OtherCommand { Value = 1 });
            rig.RunOneTick();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        AssertThat(allocated).IsEqual(0L);
        AssertThat(sum).IsEqual(2004L);
    }
}
