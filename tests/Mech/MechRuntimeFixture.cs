namespace Bulwark.Tests.Mech;

using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using Bulwark.Net.Commands;
using Bulwark.Sim.World;
using GdUnit4;
using Godot;

/// <summary>Shared helpers for in-engine mech tests (greybox sandbox scene).</summary>
internal static class MechRuntimeFixture
{
    public const string SandboxScene = "res://scenes/test/mech_sandbox.tscn";

    public static HeightField HeightField() => GD.Load<HeightFieldData>("res://data/maps/greybox/heightfield.res").ToHeightField();

    public static (Node Root, MechController Mech) Find(ISceneRunner runner)
    {
        var root = (Node)runner.Scene();
        return (root, root.GetNode<MechController>("Mech"));
    }

    public static async Task PhysicsFrames(Node anyNode, int count)
    {
        var tree = anyNode.GetTree();
        for (int i = 0; i < count; i++)
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
    }

    /// <summary>Places the mech on the terrain at (x, z) and lets it settle.</summary>
    public static async Task PlaceOnTerrain(MechController mech, HeightField hf, float x, float z, float yaw)
    {
        mech.Place(new Vector3(x, hf.Sample(x, z) + 0.3f, z), yaw);
        await PhysicsFrames(mech, 20);
    }

    /// <summary>Sends a movement command through the real host pipeline (CommandSender → loopback → dispatcher).</summary>
    public static void SendInput(float moveX, float moveForward, float aimYaw, float aimPitch = 0f, bool jump = false, bool boost = false,
        bool fireRight = false, Vector3? aimPoint = null, bool fireLeft = false, bool fireShoulder = false, bool reload = false,
        bool quickBoost = false, bool jumpHeld = false) =>
        Bootstrap.Services.Get<CommandSender>().Send(new PlayerInputCommand
        {
            MoveX = moveX,
            MoveForward = moveForward,
            AimYaw = aimYaw,
            AimPitch = aimPitch,
            Buttons = (jump ? MechButtons.Jump : MechButtons.None) | (boost ? MechButtons.Boost : MechButtons.None)
                | (fireRight ? MechButtons.FireRight : MechButtons.None)
                | (fireLeft ? MechButtons.FireLeft : MechButtons.None)
                | (fireShoulder ? MechButtons.FireShoulder : MechButtons.None)
                | (reload ? MechButtons.Reload : MechButtons.None)
                | (quickBoost ? MechButtons.QuickBoost : MechButtons.None)
                | (jumpHeld ? MechButtons.JumpHeld : MechButtons.None),
            AimPoint = aimPoint ?? Vector3.Zero,
        });
}
