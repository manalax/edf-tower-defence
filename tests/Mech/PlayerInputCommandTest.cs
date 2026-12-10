namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using Bulwark.Net;
using Bulwark.Net.Commands;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F1.1: player movement intent goes through the host-validated command pipeline.</summary>
[TestSuite]
public class PlayerInputCommandTest
{
#pragma warning disable GdUnit0501 // Godot math structs (Vector3) only; no engine needed
    private sealed class FakeMech : IMechInputSink
    {
        public readonly List<MechIntent> Received = new();
        public MechMovementStats Stats => MechMovementStats.Default;
        public Godot.Vector3 WorldPosition => Godot.Vector3.Zero;
        public void SetIntent(in MechIntent intent) => Received.Add(intent);
    }

    private sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly LoopbackTransport Transport = new();
        public readonly MechRegistry Mechs = new();
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();

        public Rig()
        {
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            MechCommands.Register(dispatcher, Mechs);
            Sender = new CommandSender(Transport, registry);
            Clock.Register(new CommandPump(Transport, dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
        }

        public void Tick() => Clock.Advance(Clock.TickDelta);
    }

    [TestCase]
    public void RoundTripsThroughSerialisation()
    {
        var cmd = new PlayerInputCommand
        {
            ClientTick = 77, MoveX = -0.5f, MoveForward = 0.25f, AimYaw = 1.5f, AimPitch = -0.3f,
            Buttons = MechButtons.Jump | MechButtons.FireRight, AimPoint = new Godot.Vector3(12.5f, -3f, 400f),
        };
        var w = new NetWriter();
        cmd.Serialize(w);
        var r = new NetReader(w.WrittenSpan);
        var back = new PlayerInputCommand();
        back.Deserialize(ref r);
        AssertThat(back.Equals(cmd)).IsTrue();
        AssertThat(r.Remaining).IsEqual(0);
    }

    [TestCase]
    public void ValidCommandReachesTheSendersMech()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { MoveX = 0.6f, MoveForward = 0.8f, AimYaw = 1f, AimPitch = 0.2f, Buttons = MechButtons.Jump });
        rig.Tick();

        AssertThat(rig.Rejected.Count).IsEqual(0);
        AssertThat(mech.Received.Count).IsEqual(1);
        var intent = mech.Received[0];
        AssertThat(intent.Move.X).IsEqualApprox(0.6f, 1e-6f);
        AssertThat(intent.Move.Y).IsEqualApprox(0.8f, 1e-6f);
        AssertThat(intent.AimYaw).IsEqualApprox(1f, 1e-6f);
        AssertThat(intent.Jump).IsTrue();
    }

    [TestCase]
    public void InvalidCommandsAreRejected()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);

        rig.Sender.Send(new PlayerInputCommand { MoveX = float.NaN });
        rig.Sender.Send(new PlayerInputCommand { AimYaw = float.PositiveInfinity });
        rig.Sender.Send(new PlayerInputCommand { MoveX = 1f, MoveForward = 1f });          // |move| = 1.41
        rig.Sender.Send(new PlayerInputCommand { AimPitch = MechMovementStats.Deg(80) });  // beyond ±60°
        rig.Tick();

        AssertThat(mech.Received.Count).IsEqual(0);
        AssertThat(rig.Rejected.Count).IsEqual(4);
        foreach (var r in rig.Rejected) AssertThat(r.Reason).IsEqual(RejectReason.InvalidArgument);
    }

    [TestCase]
    public void BoostBitsReachTheIntent()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { Buttons = MechButtons.Boost | MechButtons.QuickBoost });
        rig.Tick();

        AssertThat(mech.Received.Count).IsEqual(1);
        AssertThat(mech.Received[0].Boost).IsTrue();
        AssertThat(mech.Received[0].QuickBoost).IsTrue();
        AssertThat(mech.Received[0].Jump).IsFalse();
        AssertThat(rig.Rejected.Count).IsEqual(0);
    }

    [TestCase]
    public void ShoulderAndReloadBitsReachTheIntent()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { Buttons = MechButtons.FireShoulder | MechButtons.Reload });
        rig.Tick();
        AssertThat(mech.Received.Count).IsEqual(1);
        AssertThat(mech.Received[0].FireShoulder).IsTrue();
        AssertThat(mech.Received[0].Reload).IsTrue();
        // All 8 button bits are now in use; the next button needs a wider field (see ARCHITECTURE §12).
        AssertThat((int)(MechButtons.Jump | MechButtons.Boost | MechButtons.QuickBoost | MechButtons.FireRight
            | MechButtons.FireLeft | MechButtons.CycleLock | MechButtons.FireShoulder | MechButtons.Reload)).IsEqual(0xFF);
    }

    [TestCase]
    public void FireBitsAndAimPointReachTheIntent()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { Buttons = MechButtons.FireRight | MechButtons.FireLeft, AimPoint = new Godot.Vector3(1, 2, -300) });
        rig.Tick();
        AssertThat(mech.Received.Count).IsEqual(1);
        AssertThat(mech.Received[0].FireRight).IsTrue();
        AssertThat(mech.Received[0].FireLeft).IsTrue();
        AssertThat(mech.Received[0].AimPoint.Z).IsEqual(-300f);
    }

    [TestCase]
    public void CycleLockBitReachesTheIntent()
    {
        var rig = new Rig();
        var mech = new FakeMech();
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { Buttons = MechButtons.CycleLock });
        rig.Tick();
        AssertThat(mech.Received.Count).IsEqual(1);
        AssertThat(mech.Received[0].CycleLock).IsTrue();
    }

    [TestCase]
    public void BadAimPointsAreRejected()
    {
        var rig = new Rig();
        var mech = new FakeMech(); // at the origin
        rig.Mechs.Register(PeerIds.Host, mech);
        rig.Sender.Send(new PlayerInputCommand { AimPoint = new Godot.Vector3(float.NaN, 0, 0) });
        rig.Sender.Send(new PlayerInputCommand { AimPoint = new Godot.Vector3(0, 0, MechCommands.MaxAimDistance + 10f) });
        rig.Tick();
        AssertThat(mech.Received.Count).IsEqual(0);
        AssertThat(rig.Rejected.Count).IsEqual(2);
    }

    [TestCase]
    public void SenderWithoutMechIsRejected()
    {
        var rig = new Rig();
        rig.Sender.Send(new PlayerInputCommand());
        rig.Tick();
        AssertThat(rig.Rejected.Count).IsEqual(1);
        AssertThat(rig.Rejected[0].Reason).IsEqual(RejectReason.InvalidState);
    }

    [TestCase]
    public void RegistryAllowsOneMechPerPeer()
    {
        var mechs = new MechRegistry();
        var a = new FakeMech();
        mechs.Register(1, a);
        AssertThrown(() => mechs.Register(1, new FakeMech())).IsInstanceOf<InvalidOperationException>();
        AssertThat(mechs.Unregister(1, new FakeMech())).IsFalse();
        AssertThat(mechs.Unregister(1, a)).IsTrue();
    }
#pragma warning restore GdUnit0501
}
