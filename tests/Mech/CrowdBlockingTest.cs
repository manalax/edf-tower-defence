namespace Bulwark.Tests.Mech;

using System;
using Bulwark.Mech;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.6: swarm vs mech blocking (pure).</summary>
[TestSuite]
public class CrowdBlockingTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    private static CrowdContact At(float x, float z) => new() { Position = new Vector3(x, 0.9f, z), Radius = 0.8f, Height = 0.9f };

    /// <summary>Contacts directly ahead (−Z), packed side by side.</summary>
    private static CrowdContact[] Wall(int n)
    {
        var a = new CrowdContact[n];
        for (int i = 0; i < n; i++) a[i] = At((i - (n - 1) * 0.5f) * 0.5f, -2.3f);
        return a;
    }

    private static Vector3 Run(CrowdContact[] contacts, Vector3 v, bool boost = false, bool dash = false, float feetY = 0f)
    {
        CrowdBlocking.Resolve(new Vector3(0, feetY, 0), 1.6f, ref v, boost, dash, contacts, out _);
        return v;
    }

    [TestCase]
    public void NothingInTheWay()
    {
        var v = new Vector3(1, 0, -8);
        AssertThat(Run(Array.Empty<CrowdContact>(), v)).IsEqual(v);
        AssertThat(Run(new[] { At(0, 2.3f) }, v)).IsEqual(v); // behind
        AssertThat(Run(new[] { At(2.3f, 0) }, new Vector3(0, 0, -8))).IsEqual(new Vector3(0, 0, -8)); // beside
    }

    [TestCase]
    public void WalkingShovesAFewButADenseWallBlocks()
    {
        var v = new Vector3(0, 0, -8);
        var few = Wall(2);
        bool shove = CrowdBlocking.Resolve(Vector3.Zero, 1.6f, ref v, false, false, few, out _);
        AssertThat(shove).IsTrue();
        AssertThat(v.Z).IsEqual(-8f);
        var push = CrowdBlocking.PushOut(Vector3.Zero, 1.6f, few[0], v, 1f / 60f);
        AssertThat(push.Length()).IsGreater(0.05f);

        var blocked = Run(Wall(6), new Vector3(3, 0, -8));
        AssertThat(blocked.Z).IsEqualApprox(0f, 0.01f); // forward into the crowd removed
        AssertThat(blocked.X).IsEqualApprox(3f, 0.6f);  // sliding along it is kept (mostly)
    }

    [TestCase]
    public void BoostAndDashPushThrough()
    {
        AssertThat(Run(Wall(6), new Vector3(0, 0, -16), boost: true).Z).IsEqual(-16f);
        var dense = new CrowdContact[24];
        for (int i = 0; i < 24; i++) dense[i] = At((i % 8 - 3.5f) * 0.4f, -2.3f - i / 8 * 0.3f); // a packed block
        AssertThat(Run(dense, new Vector3(0, 0, -16), boost: true).Z).IsGreater(-1f); // too dense even for boost
        AssertThat(Run(Wall(30), new Vector3(0, 0, -22), dash: true).Z).IsEqual(-22f);
    }

    [TestCase]
    public void AirborneAboveTheirTopsIsFree()
    {
        AssertThat(Run(Wall(10), new Vector3(0, 6, -9), feetY: 1.5f).Z).IsEqual(-9f);
        AssertThat(Run(Wall(10), new Vector3(0, 6, -9), feetY: 1.2f).Z).IsGreater(-1f); // still among them
    }
#pragma warning restore GdUnit0501
}
