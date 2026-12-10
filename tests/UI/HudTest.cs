namespace Bulwark.Tests.UI;

using System;
using System.Linq;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Targets;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>F1.8 in-engine: the HUD shows the local mech's AP, energy, speed, weapons and FCS state.</summary>
[TestSuite]
[RequireGodotRuntime]
public class HudTest
{
    private sealed record Scene(Node Root, MechController Mech, Node Hud, MechCameraRig Rig, DummyTargets Dummies);

    private static async Task<Scene> Setup(string? rightArm = null)
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        if (rightArm is not null)
        {
            var pos = mech.GlobalPosition;
            mech.Free();
            mech = GD.Load<PackedScene>("res://scenes/mech/mech.tscn").Instantiate<MechController>();
            mech.Name = "Mech";
            mech.LeftArmId = "weapon.machine_gun";
            mech.RightArmId = rightArm;
            root.AddChild(mech);
            mech.GlobalPosition = pos;
        }
        await PhysicsFrames(root, 10);
        return new Scene(root, mech, root.GetNode("Hud"), root.GetNode<MechCameraRig>("CameraRig"), Bootstrap.Services.Get<DummyTargets>());
    }

    private static Godot.Collections.Dictionary State(Scene s) => s.Hud.Call("get_state").AsGodotDictionary();

    private static Vector3 Head(MechController m) =>
        m.GlobalPosition + Basis.FromEuler(new Vector3(0, m.BodyYaw, 0)) * m.Assembly!.Body.HeadCameraOffset;

    private static void Aim(MechController m, Vector3 p, bool fireRight = false, bool reload = false, bool boost = false, float forward = 0f)
    {
        var d = p - Head(m);
        SendInput(0f, forward, MathF.Atan2(-d.X, -d.Z), MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()),
            boost: boost, fireRight: fireRight, aimPoint: p, reload: reload);
    }

    private static string[] Warnings(Godot.Collections.Dictionary st) => st["warnings"].AsStringArray();

    [TestCase]
    public async Task ShowsApEnergySpeedAndScalesFrom1080p()
    {
        var s = await Setup();
        var st = State(s);
        AssertThat(st["visible"].AsBool()).IsTrue();
        AssertThat(st["ap_text"].AsString()).IsEqual("9000");
        AssertThat(st["ap_fraction"].AsSingle()).IsEqual(1f);
        AssertThat(st["energy_fraction"].AsSingle()).IsEqual(1f);
        var root = st["root_size"].AsVector2();
        AssertThat(root.X).IsGreaterEqual(1920f); // canvas_items + expand: base 1920×1080, never smaller
        AssertThat(root.Y).IsGreaterEqual(1080f);

        // Boost forward: speed readout tracks the mech, BOOST tag shows, energy drains to a red REDLINE.
        Aim(s.Mech, Head(s.Mech) + new Vector3(0, -3, -60), boost: true, forward: 1f);
        bool sawBoost = false;
        int frames = 0;
        while (!s.Mech.IsRedlined() && frames++ < 300)
        {
            await PhysicsFrames(s.Root, 1);
            st = State(s);
            sawBoost |= st["boost_tag"].AsBool();
            AssertThat(MathF.Abs(st["speed_kmh"].AsSingle() - s.Mech.GetSpeed() * 3.6f)).IsLess(8f);
        }
        await PhysicsFrames(s.Root, 2);
        st = State(s);
        AssertThat(sawBoost).IsTrue();
        AssertThat(st["energy_red"].AsBool()).IsTrue();
        AssertThat(Warnings(st)).Contains("REDLINE");

        Aim(s.Mech, Head(s.Mech) + new Vector3(0, -3, -60));
        frames = 0;
        while (s.Mech.IsRedlined() && frames++ < 200) await PhysicsFrames(s.Root, 1);
        await PhysicsFrames(s.Root, 2);
        st = State(s);
        AssertThat(st["energy_red"].AsBool()).IsFalse();
        AssertThat(Warnings(st)).NotContains("REDLINE");
    }

    [TestCase]
    public async Task LockBoxMatchesTheFcsAndGrowsInFirstPerson()
    {
        var s = await Setup();
        var st = State(s);
        float h = st["root_size"].AsVector2().Y;
        float expected = HudMath.LockBoxHalfPixels(s.Mech.GetLockBoxHalfAngle(), s.Rig.Camera.Fov, h);
        AssertThat(st["box_half"].AsSingle()).IsEqualApprox(expected, 0.5f);

        s.Rig.Toggle();
        await PhysicsFrames(s.Root, 3);
        float firstPerson = State(s)["box_half"].AsSingle();
        AssertThat(firstPerson).IsEqualApprox(HudMath.LockBoxHalfPixels(s.Mech.GetLockBoxHalfAngle(), s.Rig.Camera.Fov, h), 0.5f);
        AssertThat(firstPerson).IsGreater(expected);
        s.Rig.Toggle();
    }

    [TestCase]
    public async Task PrimaryBracketPipsAndCounterFollowTheFcs()
    {
        var s = await Setup();
        var target = s.Dummies.Position[0];
        Aim(s.Mech, target);
        await PhysicsFrames(s.Root, 100); // ≈1.7 s: soft-lock + 4 missile locks
        var st = State(s);
        AssertThat(s.Mech.GetPrimaryTargetId()).IsEqual(DummyTargets.IdOf(0));
        AssertThat(st["primary_visible"].AsBool()).IsTrue();
        var expectedScreen = s.Rig.Camera.UnprojectPosition(target);
        AssertThat(st["primary_screen"].AsVector2().DistanceTo(expectedScreen)).IsLess(25f);
        AssertThat(st["pips"].AsInt32()).IsEqual(4);
        AssertThat(st["counter"].AsString()).IsEqual("LOCK 4/4");

        Aim(s.Mech, Head(s.Mech) + new Vector3(100, 0, 0)); // look away
        await PhysicsFrames(s.Root, 40);
        st = State(s);
        AssertThat(st["primary_visible"].AsBool()).IsFalse();
        AssertThat(st["pips"].AsInt32()).IsEqual(0);
        AssertThat(st["lead_visible"].AsBool()).IsFalse();
    }

    [TestCase]
    public async Task LeadIndicatorSitsAheadOfAMovingTarget()
    {
        var s = await Setup();
        var pathCentre = s.Dummies.Position[1] with { X = 0f };
        Aim(s.Mech, pathCentre);
        int ahead = 0, samples = 0;
        for (int f = 0; f < 90; f++)
        {
            await PhysicsFrames(s.Root, 1);
            var st = State(s);
            if (!st["lead_visible"].AsBool() || s.Mech.GetPrimaryTargetId() != DummyTargets.IdOf(1)) continue;
            var cam = s.Rig.Camera;
            var pos = s.Dummies.Position[1];
            var screenVel = cam.UnprojectPosition(pos + s.Dummies.Velocity[1] * 0.5f) - cam.UnprojectPosition(pos);
            var offset = st["lead_screen"].AsVector2() - st["primary_screen"].AsVector2();
            samples++;
            if (offset.Dot(screenVel) > 0f) ahead++;
        }
        AssertThat(samples).IsGreater(30);
        AssertThat(ahead).IsGreater(samples * 8 / 10); // the ring leads the dummy (allowing for direction flips)
    }

    [TestCase]
    public async Task WeaponRowsShowAmmoReloadAndWeaponNames()
    {
        var s = await Setup();
        var away = Head(s.Mech) + new Vector3(40, -3, -40); // no soft-lock
        Aim(s.Mech, away, fireRight: true);
        await PhysicsFrames(s.Root, 30);
        Aim(s.Mech, away);
        await PhysicsFrames(s.Root, 3);
        var rows = State(s)["rows"].AsGodotArray().Select(r => r.AsGodotDictionary()).ToList();
        AssertThat(rows.Count).IsEqual(3);
        AssertThat(rows[0]["name"].AsString()).IsEqual("AR-30 ASSAULT RIFLE");
        AssertThat(rows[0]["ammo_text"].AsString()).IsEqual($"{s.Mech.GetAmmo(0)}/40");
        AssertThat(s.Mech.GetAmmo(0)).IsLess(40);
        AssertThat(rows[1]["name"].AsString()).IsEqual("MG-12 HAILSTORM");
        AssertThat(rows[2]["ammo_text"].AsString()).IsEqual("6/6");

        Aim(s.Mech, away, reload: true);
        await PhysicsFrames(s.Root, 6);
        Aim(s.Mech, away);
        var st = State(s);
        rows = st["rows"].AsGodotArray().Select(r => r.AsGodotDictionary()).ToList();
        AssertThat(rows[0]["reloading"].AsBool()).IsTrue();
        AssertThat(rows[0]["reload_progress"].AsSingle()).IsBetween(0f, 1f);
        AssertThat(Warnings(st)).Contains("RELOAD R");
    }

    [TestCase]
    public async Task EnergyWeaponRowShowsItsEnergyCost()
    {
        var s = await Setup(rightArm: "weapon.laser_rifle");
        var rows = State(s)["rows"].AsGodotArray().Select(r => r.AsGodotDictionary()).ToList();
        AssertThat(rows[0]["name"].AsString()).IsEqual("LR-5 LANCE");
        AssertThat(rows[0]["ammo_text"].AsString()).IsEqual("EN 120");
    }
}
