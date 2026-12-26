namespace Bulwark.Tests.Mech;

using System;
using System.Threading.Tasks;
using Bulwark.Mech;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>
/// F1.1 in-engine: the mech moves on the greybox terrain driven only by PlayerInputCommands.
/// The sandbox's LocalMechInput is removed so device input can't interfere.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MechControllerTest
{
    private static async Task<(ISceneRunner Runner, MechController Mech)> Setup()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        await PhysicsFrames(root, 2);
        await PlaceOnTerrain(mech, HeightField(), 0f, 70f, 0f);
        return (runner, mech);
    }

    [TestCase]
    public async Task SettlesOnTerrain()
    {
        var (_, mech) = await Setup();
        await PhysicsFrames(mech, 30);
        var hf = HeightField();
        var p = mech.GlobalPosition;
        AssertThat(mech.IsOnFloor()).IsTrue();
        AssertThat(MathF.Abs(p.Y - hf.Sample(p.X, p.Z))).IsLess(0.2f);
    }

    [TestCase]
    public async Task ForwardInputMovesWithInertiaUpToMaxSpeed()
    {
        var (_, mech) = await Setup();
        var start = mech.GlobalPosition;
        SendInput(0f, 1f, aimYaw: 0f);

        await PhysicsFrames(mech, 6); // 0.1 s
        float earlySpeed = HorizontalSpeed(mech);
        AssertThat(earlySpeed).IsLess(mech.Stats.MaxSpeed * 0.4f); // heavy: no instant top speed

        float maxSeen = 0f;
        for (int i = 0; i < 90; i++)
        {
            await PhysicsFrames(mech, 1);
            maxSeen = MathF.Max(maxSeen, HorizontalSpeed(mech));
        }
        AssertThat(maxSeen).IsLessEqual(mech.Stats.MaxSpeed + 0.05f);
        AssertThat(maxSeen).IsGreater(mech.Stats.MaxSpeed * 0.9f);
        AssertThat(mech.GlobalPosition.Z).IsLess(start.Z - 8f); // yaw 0 faces −Z (north)
    }

    [TestCase]
    public async Task YawPerPhysicsFrameNeverExceedsTurnCap()
    {
        var (_, mech) = await Setup();
        float cap = mech.Stats.TurnRate / Engine.PhysicsTicksPerSecond + 1e-4f;
        SendInput(0f, 0.5f, aimYaw: MathF.PI); // 180° flip while walking
        float turned = 0f;
        for (int i = 0; i < 90; i++)
        {
            await PhysicsFrames(mech, 1);
            AssertThat(MathF.Abs(mech.LastYawStep)).IsLessEqual(cap);
            turned += MathF.Abs(mech.LastYawStep);
        }
        AssertThat(MathF.Abs(MechMotor.AngleDelta(mech.BodyYaw, MathF.PI))).IsLess(0.01f);
        AssertThat(turned).IsEqualApprox(MathF.PI, 0.05f);
    }

    [TestCase]
    public async Task JumpLeavesGroundAndLands()
    {
        var (_, mech) = await Setup();
        float startY = mech.GlobalPosition.Y;
        SendInput(0f, 0f, aimYaw: 0f, jump: true);
        float peak = startY;
        bool leftGround = false;
        for (int i = 0; i < 40; i++)
        {
            await PhysicsFrames(mech, 1);
            peak = MathF.Max(peak, mech.GlobalPosition.Y);
            leftGround |= !mech.IsOnFloor();
        }
        AssertThat(leftGround).IsTrue();
        AssertThat(peak - startY).IsGreater(0.8f);

        SendInput(0f, 0f, aimYaw: 0f); // no further jumps
        await PhysicsFrames(mech, 60);
        AssertThat(mech.IsOnFloor()).IsTrue();
        AssertThat(MathF.Abs(mech.GlobalPosition.Y - startY)).IsLess(0.3f);
    }

    [TestCase]
    public async Task ObstaclesBlockMovement()
    {
        var (_, mech) = await Setup();
        // FOB bunker spans z ≈ 103..117 at x = 0. Walk south (+Z) into it from z = 92.
        await PlaceOnTerrain(mech, HeightField(), 0f, 92f, MathF.PI);
        SendInput(0f, 1f, aimYaw: MathF.PI);
        await PhysicsFrames(mech, 180);
        AssertThat(mech.GlobalPosition.Z).IsLess(103f - 0.5f);
    }

    [TestCase]
    public async Task StatsComeFromTheAssembledLoadout()
    {
        var (_, mech) = await Setup();
        AssertThat(mech.Launched).IsTrue();
        AssertThat(mech.Assembly).IsNotNull();
        AssertThat(mech.Stats.Equals(mech.Assembly!.Movement)).IsTrue();
        AssertThat(mech.EnergyStats.Equals(mech.Assembly.Energy)).IsTrue();
        AssertThat(mech.HeadCamera!.Position).IsEqual(mech.Assembly.Body.HeadCameraOffset);
    }

    [TestCase]
    public async Task UnknownPartLeavesMechInertAndRejected()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, _) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("Mech").Free(); // replace the sandbox mech with a broken one for the same peer
        var broken = GD.Load<PackedScene>("res://scenes/mech/mech.tscn").Instantiate<MechController>();
        broken.BodyId = "body.does_not_exist";
        root.AddChild(broken);
        await PhysicsFrames(root, 2);

        AssertThat(broken.Launched).IsFalse();
        AssertThat(string.Join(" ", broken.LaunchProblems)).Contains("body.does_not_exist");
        AssertThat(Bulwark.Core.Bootstrap.Services.Get<MechRegistry>().TryGet(broken.PeerId, out _)).IsFalse();
    }

    [TestCase]
    public async Task BoostDrainsToRedlineThenRecoversAt30Percent()
    {
        var (_, mech) = await Setup();
        // Boost east along the flat build zone (yaw −90° faces +X).
        SendInput(0f, 1f, aimYaw: -MathF.PI / 2, boost: true);
        float maxSpeed = 0f;
        int frames = 0;
        while (!mech.Energy.Redlined && frames < 400)
        {
            await PhysicsFrames(mech, 1);
            maxSpeed = MathF.Max(maxSpeed, HorizontalSpeed(mech));
            frames++;
        }
        AssertThat(mech.Energy.Redlined).IsTrue();
        AssertThat(maxSpeed).IsGreater(mech.Stats.MaxSpeed + 3f);
        float expectedFrames = mech.EnergyStats.Capacity / mech.Stats.BoostDrain * Engine.PhysicsTicksPerSecond;
        AssertThat((float)frames).IsEqualApprox(expectedFrames, 6f);

        // Still holding boost: locked out, speed settles back to normal.
        await PhysicsFrames(mech, 50);
        AssertThat(HorizontalSpeed(mech)).IsLessEqual(mech.Stats.MaxSpeed + 0.05f);

        SendInput(0f, 0f, aimYaw: -MathF.PI / 2); // release
        float pctWhenCleared = -1f;
        for (int i = 0; i < 200 && pctWhenCleared < 0; i++)
        {
            await PhysicsFrames(mech, 1);
            if (!mech.Energy.Redlined) pctWhenCleared = mech.Energy.Fraction(mech.EnergyStats);
        }
        AssertThat(pctWhenCleared).IsGreaterEqual(0.30f);
        AssertThat(pctWhenCleared).IsLess(0.32f);
    }

    [TestCase]
    public async Task HoldingJumpFiresJetsHigherThanAPlainJump()
    {
        var (_, mech) = await Setup();
        float startY = mech.GlobalPosition.Y;

        SendInput(0f, 0f, aimYaw: 0f, jump: true);
        float plainPeak = await PeakAbove(mech, startY, 90);
        SendInput(0f, 0f, aimYaw: 0f);
        await PhysicsFrames(mech, 40);

        // Boost alone no longer lifts: same height as a plain jump.
        SendInput(0f, 0f, aimYaw: 0f, jump: true, boost: true);
        float boostOnlyPeak = await PeakAbove(mech, startY, 90);
        AssertThat(boostOnlyPeak).IsEqualApprox(plainPeak, 0.15f);
        SendInput(0f, 0f, aimYaw: 0f);
        await PhysicsFrames(mech, 40);

        // Holding Jump fires the jump jets, no boost needed.
        SendInput(0f, 0f, aimYaw: 0f, jump: true, jumpHeld: true);
        float jetPeak = await PeakAbove(mech, startY, 90);
        AssertThat(jetPeak).IsGreater(plainPeak + 2f);
        AssertThat(mech.Energy.Current).IsLess(mech.EnergyStats.Capacity);
    }

    private static async Task<float> PeakAbove(MechController mech, float baseY, int frames)
    {
        float peak = baseY;
        for (int i = 0; i < frames; i++)
        {
            await PhysicsFrames(mech, 1);
            peak = MathF.Max(peak, mech.GlobalPosition.Y);
        }
        return peak - baseY;
    }

    private static float HorizontalSpeed(MechController mech) => new Vector2(mech.Velocity.X, mech.Velocity.Z).Length();
}
