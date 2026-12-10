namespace Bulwark.Tests.Mech;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bulwark.Core;
using Bulwark.Mech;
using Bulwark.Presentation;
using Bulwark.Sim.Projectiles;
using GdUnit4;
using Godot;
using static Bulwark.Tests.Mech.MechRuntimeFixture;
using static GdUnit4.Assertions;

/// <summary>
/// F1.5 AC: the assault rifle fires visible projectiles that impact terrain with a hit VFX.
/// Driven through the real pipeline: PlayerInputCommand → host weapons → projectile pool → renderer,
/// impact event → relay → GDScript VFX pool.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class RifleFireTest
{
    private static async Task<(Node Root, MechController Mech)> Setup()
    {
        var runner = ISceneRunner.Load(SandboxScene, autoFree: true);
        _runner = runner;
        var (root, mech) = Find(runner);
        root.GetNode("LocalMechInput").Free();
        root.GetNode("TrainingRange").Free(); // no lock targets: these tests check the crosshair (non-soft-lock) path
        await PhysicsFrames(root, 2);
        return (root, mech);
    }

    private static ISceneRunner? _runner;

    [TestCase]
    public async Task RifleHitsTerrainWithVisibleTracersAndVfx()
    {
        var (root, mech) = await Setup();
        var hf = HeightField();
        // Whole shot line over the flat build zone (z 52..88), so every round lands at the aim point.
        await PlaceOnTerrain(mech, hf, 0f, 85f, 0f);
        var aim = new Vector3(0f, hf.Sample(0f, 56f), 56f);

        var impacts = new List<ProjectileImpact>();
        var events = Bootstrap.Services.Get<EventBus>();
        EventCallback<ProjectileImpact> onImpact = (in ProjectileImpact e) => impacts.Add(e);
        events.Subscribe(onImpact);
        try
        {
            var renderer = root.GetNode<ProjectileRenderer>("ProjectileRenderer");
            var pool = Bootstrap.Services.Get<PlayerProjectiles>().Pool;
            int maxVisible = 0, maxLive = 0;

            SendInput(0f, 0f, aimYaw: 0f, aimPitch: -0.05f, fireRight: true, aimPoint: aim);
            for (int i = 0; i < 60; i++) // 60 physics frames = 1 s of fire at 600 rpm
            {
                await PhysicsFrames(root, 1);
                maxVisible = Math.Max(maxVisible, renderer.VisibleCount);
                maxLive = Math.Max(maxLive, pool.Count);
            }
            SendInput(0f, 0f, aimYaw: 0f, aimPitch: -0.05f, aimPoint: aim);
            await PhysicsFrames(root, 20);

            AssertThat(mech.ShotsFired).IsGreaterEqual(9L);
            AssertThat(maxLive).IsGreater(0);
            AssertThat(maxVisible).IsGreater(0);
            AssertThat(impacts.Count).IsEqual((int)mech.ShotsFired);
            foreach (var hit in impacts)
            {
                AssertThat(hit.Surface).IsEqual(ImpactSurface.Terrain);
                // 0.6° spread on a ~4° grazing shot moves the landing point up to ~2.5 m along the line of fire.
                AssertThat(hit.Position.DistanceTo(aim)).IsLess(3f);
                AssertThat(MathF.Abs(hit.Position.Y - hf.Sample(hit.Position.X, hit.Position.Z))).IsLess(0.1f);
                AssertThat(hit.OwnerId).IsEqual(mech.PeerId);
            }

            var vfx = root.GetNode("ImpactVfx");
            AssertThat(vfx.Get("spawned").AsInt32()).IsEqual(impacts.Count);
            AssertThat(root.GetNode<ImpactEventRelay>("ImpactEventRelay").Relayed).IsEqual(impacts.Count);
        }
        finally
        {
            events.Unsubscribe(onImpact);
        }
    }

    [TestCase]
    public async Task RifleHitsStaticPropsToo()
    {
        var (root, mech) = await Setup();
        var hf = HeightField();
        // Facing the FOB bunker (z ≈ 103..117) from the north at z = 90, aiming at its wall.
        await PlaceOnTerrain(mech, hf, 0f, 90f, MathF.PI);
        var aim = new Vector3(0f, hf.Sample(0f, 103f) + 3f, 103f);

        var impacts = new List<ProjectileImpact>();
        var events = Bootstrap.Services.Get<EventBus>();
        EventCallback<ProjectileImpact> onImpact = (in ProjectileImpact e) => impacts.Add(e);
        events.Subscribe(onImpact);
        try
        {
            SendInput(0f, 0f, aimYaw: MathF.PI, fireRight: true, aimPoint: aim);
            await PhysicsFrames(root, 20);
            SendInput(0f, 0f, aimYaw: MathF.PI, aimPoint: aim);
            await PhysicsFrames(root, 10);

            AssertThat(impacts.Count).IsGreater(0);
            foreach (var hit in impacts)
            {
                AssertThat(hit.Surface).IsEqual(ImpactSurface.Static);
                AssertThat(hit.Position.Z).IsEqualApprox(103f, 0.2f);
                AssertThat(hit.Normal.Z).IsLess(-0.9f); // bunker's north face points toward the shooter
            }
        }
        finally
        {
            events.Unsubscribe(onImpact);
        }
    }
}
